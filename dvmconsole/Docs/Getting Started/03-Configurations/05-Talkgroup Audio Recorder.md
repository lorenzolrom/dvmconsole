# Talkgroup Audio Recorder

This page covers the built-in **Talkgroup Audio Recorder (TAR)** feature.

TAR records selected talkgroups to local `.wav` files and stores a matching `.json` metadata sidecar for each recording.

---

# Open TAR

Open TAR from:

```
Tools > Talkgroup Audio Recorder Viewer
Settings > Talkgroup Audio Recorder Configuration
```

Use **Recordings** to review and play recordings.

Use **Talkgroup Audio Recorder Configuration** to choose the recording folder and decide which talkgroups TAR records.

---

# What TAR Records

TAR records per-call audio, not one long continuous file.

For P25, DMR, and NXDN, a source RID change starts a separate call in TAR and call history, even if the upstream source reuses its stream ID. Analog calls retain late RID updates, such as a post-transmission MDC ID, in the same recording and history entry.

Enabling TAR during a call records from that point onward and links the recording to the existing history entry.

It can record:

- received call audio on TAR-enabled talkgroups
- console-originated transmit audio on TAR-enabled talkgroups
- calls that a patch sends to TAR-enabled talkgroups

A patched call is recorded as TX on each TAR-enabled talkgroup the patch sends it to, with the radio ID it goes out with. If the talkgroup it came from is TAR-enabled too, the call is also recorded there as RX. Ignored RIDs apply to both.

TAR only records when both of these are true:

- TAR is enabled for the talkgroup in Talkgroup Audio Recorder Configuration
- the resource is selected in the main console so the console is actively monitoring or using that path

If a talkgroup is TAR-enabled but the resource is not selected, TAR does not capture live call audio for that resource.

---

# Recording Folder

TAR requires a valid recording folder.

Default location:

```
Documents\DVMConsole\TAR
```

You can change this in:

```
Settings > Talkgroup Audio Recorder Configuration
```

If the folder does not exist, the console creates it when TAR settings are saved.

---

# Enable Recording

In the Talkgroup Audio Recorder Configuration window:

- channels are grouped by console tab
- each row is keyed by system and TGID; the same TGID on another system is separate
- check **Record** to enable TAR on that talkgroup
- set **Keep Days** for retention, or 0 to keep recordings forever
- use **Enable All in Tab** or **Disable All in Tab** to change every talkgroup in the tab
- optionally enter ignored subscriber IDs in **Ignore RIDs**

Right-click a **Record** cell and choose **Fill Up** or **Fill Down** to copy its checked or unchecked value to the rows above or below in the current tab. This follows the displayed sort order and leaves retention and ignored RIDs unchanged. Matching resources in other tabs stay synchronized. Click **Save** to apply the changes. The recording folder is also kept only by **Save**.

After TAR is enabled for a talkgroup, you must still select that resource on the main console for TAR to record live activity on it.

Ignored subscriber IDs are useful for excluding known announcement or non-essential sources from TAR on a specific talkgroup.

Enter multiple ignored subscriber IDs separated by commas, spaces, or semicolons.

Example:

```text
1001, 1002 1003;1004
```

---

# Channel Indicator

When TAR is enabled for a talkgroup, the resource card shows a small purple:

```text
TAR
```

label inside the card.

If TAR is not enabled for that talkgroup, nothing is shown.

---

# Talkgroup Audio Recorder Viewer

The viewer opens with the newest recordings first and shows how many match the filters.

- Double-click a recording to play it, or select it and click **Play**.
- Right-click a recording to play it, show it in its folder, or delete it. Deleting cannot be undone.
- **Show Folder** opens the recording folder.
- **Columns** shows or hides columns.

---

# Playback From History

Double-click a call in **Event History** to play that call's recording without opening the viewer.

- TAR must have captured the call while recording was enabled for that talkgroup.
- Playback is available after the call ends and its recording is saved.
- Console transmit calls and patched calls in Event History can also be played when TAR recorded them.
- Use **Stop Playback** to stop. Playing another call in the same history window replaces the current playback, and closing the window stops it.
- Calls without saved audio, ignored RIDs, and recordings removed by retention or deletion cannot be played. The history window shows a status message when audio is unavailable.
- Playback uses local system audio output, like the viewer.

---

# Advanced Filters

Search all fields, or filter by direction, protocol, or encryption, at the top of the viewer. Expand **Advanced Filters** to narrow results further.

Available filters include:

- free text search across key fields
- Direction
- Protocol
- Encryption
- System
- Channel
- Talkgroup ID
- Subscriber ID
- Alias
- Start Date
- End Date

Use **Clear Filters** to reset the current filter set.

---

# Retention

TAR retention is real file cleanup.

For each configured system/talkgroup resource, **Keep Days** controls how long recordings are kept on disk.

Behavior:

- TAR scans saved recording metadata
- TAR checks the current configured retention for that system and TGID
- if a recording is older than the allowed age, TAR deletes:
  - the `.wav` audio file
  - the matching `.json` metadata file

Important notes:

- `0` days means keep recordings indefinitely
- retention is based on the recording end time in UTC
- cleanup uses the **current** TAR config for that system and TGID at cleanup time
- each recording follows the codeplug it was made with: its current **Keep Days**, also while another codeplug is open, or the days saved with the recording if that codeplug is gone
- recordings from before each codeplug had its own setup are kept for the longer of the days saved with them and the current **Keep Days**
- disabling **Record** stops new recordings; it does not change **Keep Days** or pause cleanup of existing recordings
- to keep existing recordings indefinitely, set **Keep Days** to `0`
- if you later shorten retention for a talkgroup, older existing recordings for that talkgroup can be deleted on the next cleanup pass

Cleanup runs when:

- TAR configuration is saved
- the console loads a codeplug and TAR initializes

Recordings are resolved from matching `.json` and `.wav` files in the current TAR folder,
not from an old absolute path saved inside the metadata. When copying or moving a library,
keep each pair together. A copied cache does not authorize access to the original library.
Linked files and folders (including directory junctions) are excluded from library access.

If a recording cannot be deleted, TAR reports the failure and keeps the remaining entry
available for retry. If only the metadata remains after a partial deletion, audio playback
is unavailable, but deletion can be retried after the file lock or access problem is resolved.
Console shutdown waits for pending recordings to finish saving before TAR cleanup completes.

---

# Recording Folder Structure

TAR stores recordings in UTC-organized folders for easier browsing.

Folder layout:

```text
<TAR Root>\
  YYYY-MM-DD\
    <TalkgroupName>_TG<id>\
      HH\
        <recording>.wav
        <recording>.json
```

Example structure:

```text
TAR\
  2026-05-02\
    Dispatch 1_TG3100\
      22\
        20260502T221530.125Z_RX_System1_Dispatch1_TG3100_SRC1001_ab12cd34.wav
        20260502T221530.125Z_RX_System1_Dispatch1_TG3100_SRC1001_ab12cd34.json
```

The viewer shows timestamps in the local system timezone, but TAR filenames and metadata timestamps are stored in UTC.

---

# Metadata

Each recording writes a `.json` file alongside the `.wav`.

Metadata includes:

- recording direction (`RX` or `TX`)
- protocol
- UTC start time
- UTC end time
- duration
- system name
- channel name
- talkgroup ID
- talkgroup name
- subscriber ID
- subscriber alias
- console ID
- console name
- encryption status
- encryption algorithm, when known
- encryption key ID, when known
- stream ID
- file size
- sample rate / bit depth / channel count

This metadata is used by the viewer and also makes the raw archive easier to search or process outside the app if needed.

---

# Notes

- TAR records to `.wav`
- TAR writes a `.json` sidecar for each recording
- TAR trims leading and trailing silence before finalizing the saved file
- Playback uses local system audio output
- deleting a recording from the Viewer removes both the `.wav` and `.json`
