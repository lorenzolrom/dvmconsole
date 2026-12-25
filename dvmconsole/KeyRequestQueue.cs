// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2026 DVMProject Authors
*
*/

namespace dvmconsole
{
    /// <summary>
    /// Progress of an FNE key request.
    /// </summary>
    internal enum KeyRequestState
    {
        None,
        Queued,
        Requesting,
        Received,
        NoReply
    }

    /// <summary>
    /// Sends key requests one at a time per FNE system. An FNE that has to ask its own master for a key remembers
    /// only one outstanding request per console, so requests sent back to back replace each other and their keys
    /// never arrive.
    /// </summary>
    internal sealed class KeyRequestQueue
    {
        public const int REPLY_TIMEOUT_MS = 1500;
        public const int MAX_ATTEMPTS = 3;

        private sealed class Request
        {
            public byte Algorithm;
            public ushort Id;
            public bool Force;
            public int Attempt;
            public readonly TaskCompletionSource<bool> Answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        private sealed class SystemQueue
        {
            public readonly LinkedList<Request> Pending = new();
            public readonly HashSet<(byte, ushort)> NoReply = new();
            public readonly Dictionary<ushort, DateTime> Received = new();
            public readonly CancellationTokenSource Cancel = new();
            public Request InFlight;
            public bool Running;
        }

        private readonly object sync = new();
        private readonly Dictionary<string, SystemQueue> systems = new(StringComparer.OrdinalIgnoreCase);
        private readonly Func<string, byte, ushort, bool, bool> send;
        private readonly int replyTimeoutMs;

        /// <summary>
        /// Raised with the system name whenever a request changes state.
        /// </summary>
        public event Action<string> Changed;

        /// <summary>
        /// Initializes a new instance of the <see cref="KeyRequestQueue"/> class.
        /// </summary>
        /// <param name="send">Sends one request now; returns false when it cannot or need not be sent. The last argument
        /// asks for the key even if it is already loaded.</param>
        /// <param name="replyTimeoutMs">Time to wait for a key before asking again, in milliseconds.</param>
        public KeyRequestQueue(Func<string, byte, ushort, bool, bool> send, int replyTimeoutMs = REPLY_TIMEOUT_MS)
        {
            this.send = send ?? throw new ArgumentNullException(nameof(send));
            this.replyTimeoutMs = replyTimeoutMs;
        }

        /// <summary>
        /// Adds a request unless the same key is already waiting.
        /// </summary>
        /// <param name="system">FNE system name.</param>
        /// <param name="algorithm">Key service algorithm ID.</param>
        /// <param name="id">Key ID.</param>
        /// <param name="next">Send before the requests already waiting, for an operator's own request.</param>
        /// <param name="force">Ask even if the key is already loaded.</param>
        /// <returns>True when a new request was added.</returns>
        public bool Enqueue(string system, byte algorithm, ushort id, bool next = false, bool force = false)
        {
            string name = Normalize(system);
            if (name.Length == 0)
                return false;

            SystemQueue queue;
            bool start;
            lock (sync)
            {
                if (!systems.TryGetValue(name, out queue))
                    systems[name] = queue = new SystemQueue();
                if (IsSame(queue.InFlight, algorithm, id) || queue.Pending.Any(item => IsSame(item, algorithm, id)))
                    return false;

                queue.NoReply.Remove((algorithm, id));
                queue.Received.Remove(id);
                Request request = new Request { Algorithm = algorithm, Id = id, Force = force };
                if (next)
                    queue.Pending.AddFirst(request);
                else
                    queue.Pending.AddLast(request);
                start = !queue.Running;
                queue.Running = true;
            }

            Changed?.Invoke(name);
            if (start)
                _ = RunAsync(name, queue);
            return true;
        }

        /// <summary>
        /// Records an arriving key, letting the next request go out.
        /// </summary>
        /// <remarks>An FNE answers by key ID, so that is what is matched.</remarks>
        public void Answered(string system, ushort id)
        {
            string name = Normalize(system);
            Request answered;
            lock (sync)
            {
                if (!systems.TryGetValue(name, out SystemQueue queue))
                    return;
                foreach (Request request in queue.Pending.Where(item => item.Id == id).ToList())
                    queue.Pending.Remove(request);
                queue.NoReply.RemoveWhere(item => item.Item2 == id);
                queue.Received[id] = DateTime.Now;
                answered = queue.InFlight?.Id == id ? queue.InFlight : null;
            }

            answered?.Answered.TrySetResult(true);
            Changed?.Invoke(name);
        }

        /// <summary>
        /// Drops every request for a system, for example when it disconnects.
        /// </summary>
        public void Cancel(string system)
        {
            string name = Normalize(system);
            lock (sync)
            {
                if (!systems.Remove(name, out SystemQueue queue))
                    return;
                queue.Pending.Clear();
                queue.Cancel.Cancel();
            }
            Changed?.Invoke(name);
        }

        /// <summary>
        /// Gets where a request stands and which attempt it is on.
        /// </summary>
        public (KeyRequestState State, int Attempt) GetState(string system, byte algorithm, ushort id)
        {
            lock (sync)
            {
                if (!systems.TryGetValue(Normalize(system), out SystemQueue queue))
                    return (KeyRequestState.None, 0);
                if (IsSame(queue.InFlight, algorithm, id))
                    return (KeyRequestState.Requesting, queue.InFlight.Attempt);
                if (queue.Pending.Any(item => IsSame(item, algorithm, id)))
                    return (KeyRequestState.Queued, 0);
                return queue.NoReply.Contains((algorithm, id)) ? (KeyRequestState.NoReply, MAX_ATTEMPTS) :
                    queue.Received.ContainsKey(id) ? (KeyRequestState.Received, 0) : (KeyRequestState.None, 0);
            }
        }

        /// <summary>
        /// Gets when a key last arrived, or null.
        /// </summary>
        public DateTime? GetReceivedTime(string system, ushort id)
        {
            lock (sync)
                return systems.TryGetValue(Normalize(system), out SystemQueue queue) && queue.Received.TryGetValue(id, out DateTime at) ? at : null;
        }

        private async Task RunAsync(string name, SystemQueue queue)
        {
            CancellationToken token = queue.Cancel.Token;
            try
            {
                while (true)
                {
                    Request request;
                    lock (sync)
                    {
                        if (token.IsCancellationRequested || queue.Pending.Count == 0)
                        {
                            queue.InFlight = null;
                            queue.Running = false;
                            return;
                        }
                        request = queue.Pending.First.Value;
                        queue.Pending.RemoveFirst();
                        queue.InFlight = request;
                    }

                    bool sent = false;
                    bool answered = false;
                    while (!answered && request.Attempt < MAX_ATTEMPTS)
                    {
                        lock (sync)
                            request.Attempt++;
                        if (!send(name, request.Algorithm, request.Id, request.Force))
                            break;
                        sent = true;
                        Changed?.Invoke(name);
                        answered = await Task.WhenAny(request.Answered.Task, Task.Delay(replyTimeoutMs, token)) == request.Answered.Task;
                        token.ThrowIfCancellationRequested();
                    }

                    lock (sync)
                    {
                        queue.InFlight = null;
                        if (sent && !answered && !request.Answered.Task.IsCompleted)
                            queue.NoReply.Add((request.Algorithm, request.Id));
                    }
                    Changed?.Invoke(name);
                }
            }
            catch (OperationCanceledException)
            {
                /* stub */
            }
            catch (Exception ex)
            {
                Log.WriteWarning($"({name}) Key requests stopped: {ex.Message}");
                // Only here: a normal finish clears this itself, and another request may have restarted the queue since.
                lock (sync)
                {
                    queue.InFlight = null;
                    queue.Running = false;
                }
            }
        }

        private static bool IsSame(Request request, byte algorithm, ushort id) =>
            request != null && request.Algorithm == algorithm && request.Id == id;

        private static string Normalize(string system) => system?.Trim() ?? string.Empty;
    }
}
