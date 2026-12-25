// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2025 Caleb, K4PHP
*
*/

using NAudio.Wave;

namespace dvmconsole
{
    /// <summary>
    /// 
    /// </summary>
    public class GainSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider source;
        private float gain = 1.0f;

        /*
        ** Properties
        */

        /// <summary>
        /// 
        /// </summary>
        public WaveFormat WaveFormat { get; }

        /// <summary>
        /// 
        /// </summary>
        public float Gain
        {
            get => gain;
            set => gain = Math.Max(0, value);
        }

        /// <summary>
        /// Additional linear gain for received radio audio.
        /// </summary>
        public float Boost { get; set; } = 1.0f;

        /*
        ** Methods
        */

        /// <summary>
        /// Initializes a new instance of the <see cref="GainSampleProvider"/> class.
        /// </summary>
        /// <param name="source"></param>
        /// <exception cref="ArgumentNullException"></exception>
        public GainSampleProvider(ISampleProvider source)
        {
            this.source = source ?? throw new ArgumentNullException(nameof(source));
            WaveFormat = source.WaveFormat;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="buffer"></param>
        /// <param name="offset"></param>
        /// <param name="count"></param>
        /// <returns></returns>
        public int Read(float[] buffer, int offset, int count)
        {
            int samplesRead = source.Read(buffer.AsSpan(offset, count));
            Apply(buffer.AsSpan(offset, samplesRead));

            return samplesRead;
        }

        public int Read(Span<float> buffer)
        {
            int samplesRead = source.Read(buffer);
            Apply(buffer[..samplesRead]);

            return samplesRead;
        }

        private void Apply(Span<float> samples)
        {
            float total = gain * Boost;
            for (int i = 0; i < samples.Length; i++)
                samples[i] = total > 1.0f ? SoftLimit(samples[i] * total) : samples[i] * total;
        }

        /// <summary>
        /// Rounds off peaks above 80 % of full scale instead of clipping them.
        /// </summary>
        internal static float SoftLimit(float sample)
        {
            const float knee = 0.8f;
            float level = Math.Abs(sample);
            if (level <= knee)
                return sample;
            return MathF.CopySign(knee + (1 - knee) * MathF.Tanh((level - knee) / (1 - knee)), sample);
        }
    } // public class GainSampleProvider : ISampleProvider
} // namespace dvmconsole
