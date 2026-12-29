# Settings Reference

This page lists the console's menus and what each command does.

---

# DVM Console Menu

## About DVM Console

Shows version and project information.

## Settings

Opens the Settings window. The shortcut is **Ctrl+,**.

### General

- **Talk permit tone:** plays a short tone on this computer when keying up. It is not transmitted.
- **Restore selected channels:** selects the channels that were selected when the console last closed. Selected encrypted resources request their keys shortly after their FNE connects. Turned off, the console starts with nothing selected and default volumes.
- **Restore enabled patches:** turns on the patches that were on when the console last closed. Patch members are always kept. Off by default.

### Backup

Moves saved preferences between machines without copying `UserSettings.json`, for everything or for selected zone tabs. Importing for selected tabs leaves other resources and groups alone. An invalid or failed import leaves the existing settings unchanged.

The transfer file is a portable JSON file. You can choose which categories to export or import, including:

- console layout, widget positions, region frames, and hidden and reordered zone tabs
- audio routing and volumes
- TAR configuration
- patch and multi-select group state
- custom alert tones
- toolbar clocks
- startup restore state
- user preferences
- call history window preferences
- PTT keys and selectable encryption state

Press `Ctrl+A` in the transfer window to select all categories and zone tabs.

To share only part of a console layout, enable **Limit transfer to selected zone tabs** and check the zones you want to include. Zone-scoped transfers only include resource/tab-scoped data, such as resource positions, per-resource volume/routing, TAR settings, selectable encryption state, selected resources, web streams, tone presets, timed announcements, and patch/multi-select memberships for those resources.

Global settings are intentionally skipped during a zone-scoped transfer so an imported file does not overwrite the other console's window size, global audio devices, clocks, PTT keys, theme, startup behavior, or unrelated tabs.

During a zone-scoped import, a patch is left unchanged if some of its current members are not selected and the imported patch has a different one-way source or direction. Console lists the patches it skipped. To replace one, select the zones of all its current members and import again.

On import, only the selected categories are replaced. The console reloads the current codeplug/widgets after import so layout and routing changes take effect immediately.

**Reset All Settings** clears the saved window layout, card positions, audio routing, selected channels, and other preferences. Codeplugs are not changed, and the ones that are not open keep their own card positions, patches and tones. It cannot be undone, so export the settings first.

## Audio Settings

Microphone, speakers, and Receive Boost. See **Audio Settings** for details.

## PTT Keys

Sets five single-key PTT keys and whether they work while the console is in the background. Green follows the Ctrl + left-click primary resource; blue, amber, violet, and cyan each key one resource. Several keys can be held at once. See [Console Operation](01-Console%20Operation.md) for selection and release behavior.

## Recording Setup

Chooses the recording folder and which talkgroups are recorded. See **Configurations > Talkgroup Audio Recorder**.

## Toolbar Clocks

Controls the optional clocks shown in the top-right toolbar area. Up to eight clocks can be enabled.

Each clock has:

- an enable/disable checkbox
- a UTC offset, such as `UTC+00`, `UTC-05`, or `UTC+09`
- a preset box color for visual grouping

The window also controls the shared clock display format:

- `Use 24-hour time`
- `Show seconds`

Clock settings are saved and restored on startup. Enabled clock slots, UTC offsets, colors, 12/24-hour mode, and seconds display are all sticky user preferences.

## Console GPIO

Select the USB controller's COM port, then select a relay and check the triggers that should turn it on. Any checked trigger activates the relay. Clear all triggers to leave it unused, or select **Disabled** as the COM port to turn off automatic relay control. **Save** stores these settings in the current Console profile.

**Any TX** covers PTT, alerts, QCII, DTMF, and patch forwarding. **Transmit Error** turns the relay on for three seconds when a transmission is refused. **FNE Disconnected** stays on while any configured FNE is stopped or disconnected and clears when all are connected. **FNE Connection Change** pulses on each connect or disconnect.

**Test relay** pulses the selected relay on the selected port, including unused relays. If the port is already active, Console resumes its assigned outputs after the pulse. **Test relays 1-8 on Console startup** runs the sequence once when the controller first connects after launch.

The **Switch Inputs** tab configures six normally open switches on Arduino A0-A5
to GND, using Console GPIO v2 firmware. All inputs default to **Disabled**. Available
actions include momentary PTT bindings 1-5, acknowledge received pages, reconnect
one/all FNEs, send a P25 page to an explicit system/RID, mute local RX, and cancel
active outgoing tones. PTT never latches; reconnect interrupts calls. Local RX mute
does not affect TAR, patch forwarding, or alert sounds, and can be cleared with
**Radio > Unmute Receive (Muted by GPIO)**. Input actions are suspended while this dialog is open.

One-shot actions require release and another press, with a five-second cooldown
per action shared across inputs. Holding a switch never repeats an action, and
presses during cooldown are ignored, not queued. PTT and momentary RX mute are exempt.

Release switches after startup, reconnect, or configuration changes before using
them. Disconnecting the controller releases its PTT requests without releasing
other PTT sources. Relay-only v1 firmware remains supported, without switch inputs.

**Optional hardware:** See [DVMConsole - GPIO Relay & Light Tower](https://makerworld.com/en/models/3862581-dvmconsole-gpio-relay-light-tower#profileId-4469149) on MakerWorld for the printable enclosure files, bill of materials (BOM), and PDF build guide. Use **Test relay** to check each light before assigning triggers.

---

# File Menu

## New, Open and Edit Codeplug

**Open Codeplug** opens a `.yml`, `.yaml` or `.json` codeplug, or a `.zip` exported with its setup. You can also drag the file onto the console window. **Open Recent** lists the codeplugs you have opened, the last used first, and can move one to the Recycle Bin.

Console works on its own copy, so your file is never changed. The file is checked before the open codeplug is replaced. If it cannot be loaded, the codeplug you had open stays in use.

**New Codeplug** and **Edit Codeplug** open the Codeplug Editor. See [Codeplug Creation](../03-Configurations/01-Codeplug%20Creation.md).

## Export Codeplug

Saves the open codeplug as a file, or as a `.zip` with its setup, with or without passwords.

## Reload and Close Codeplug

**Reload Codeplug** (**Ctrl+R**) reconnects to every FNE system, and reads the file the codeplug was opened from again if it has changed. **Close Codeplug** disconnects and returns to the start screen.

Console asks first when reloading, closing, opening another codeplug or quitting would cut off your own transmission, a tone or a patch.

A channel with an unknown mode is loaded as receive-only, and an invalid DMR slot becomes slot 1. The console lists each one after loading.

The console opens the last codeplug when it starts. If there is none, it opens `codeplug.yml` or `codeplug.json` from the console folder when that file exists.

## Show Console Folder

Opens the folder that holds the console's own files: its settings, and the codeplugs it keeps in `Configurations`.

---

# View Menu

## Go to Tab

Lists the tabs. **Ctrl+1** to **Ctrl+9** go to the first nine.

## Manage Tabs

Shows, hides, and reorders tabs. Changes apply at once.

- Clear a tab's box to hide it. Hidden zones move behind the **More** tab. Their resources and web streams stay off, but their layout and settings are kept. One tab always stays visible.
- Drag a tab to move it, or select it and press **Alt+Up** or **Alt+Down**. **Reset Order** returns to the codeplug's order.

You can also right-click a tab and choose **Hide Zone** or **Show All Zones**.

## Call History

Opens the call history. The shortcut is **Ctrl+Y**. See [Console Operation](01-Console%20Operation.md).

## Dock Call History in Main Window

Keeps the call history at the bottom of the main window.

## Recordings

Lists saved recordings. The shortcut is **Ctrl+Shift+Y**.

## Lock Layout

Prevents cards and status widgets from being moved and makes region frames click-through. The shortcut is **Ctrl+Shift+K**.

### Region Frames

Turn off **View > Lock Layout**, right-click the tab background, and choose **Draw Region**. Drag a rectangle around the area to label, then enter a name and choose a color. Leave a little room above the cards for the label. Press **Esc** or right-click to cancel drawing.

Drag the label to move only the frame. Drag the bottom-right handle to resize it. Drawing, moving, and resizing snap to the same 5-unit grid as resource cards. Right-click the label to edit or delete the frame.

To move frames and cards together, left-drag from empty space across the frame labels and cards you want. Right-drag a highlighted card to move the selection as a block. The frame interior does not count toward selection, and cards inside a frame are not automatically included. Frames do not affect patching or transmission.

Frames are saved by tab name in **Console Layout** and are included when transferring selected zone tabs. Each codeplug has its own frames.

## Fit Tab to Window

Scales each tab down so that everything on it fits the window. Turned off, a tab scrolls to every card on it. Card positions do not change.

## Show on Tabs

Shows or hides the channel cards, system status, and alert tones on the tabs.

## Reset Tab Layout

Puts the current tab's cards back in a grid.

## Dark Mode

Toggles the app theme. Dark mode is the default for new settings; your saved theme preference is restored on startup.

## Background Image

Chooses or removes a picture behind the cards.

## Always on Top

Keeps the console above other windows.

---

# Radio Menu

## Release All PTT

Ends every transmission started by PTT, including group PTT. Patches keep forwarding, and tones keep playing. The shortcut is **Esc**.

## Clear All Emergencies

Stops the emergency alarm and the flashing cards and tabs. Same as **Clear Emergency** on the toolbar. See [Console Operation](01-Console%20Operation.md).

## Unmute Receive (Muted by GPIO)

Shown only while a Console GPIO switch mutes receive audio.

## Select All on Tab and Deselect All on Tab

Select or deselect every resource on the current tab. The shortcuts are **Ctrl+Shift+A** and **Ctrl+Shift+D**.

## Groups & Patches

Opens the Groups & Patches window. The shortcut is **Ctrl+G**.

## Page, Check, Inhibit, and Uninhibit Radio

Open the Radio Command window. See [Console Operation](01-Console%20Operation.md).

## Latch PTT

When enabled, a click on PTT keys up and the next click ends the transmission. When disabled, hold PTT to transmit. Off by default, and saved.

## Mute Receive While Transmitting

When enabled, local speakers are muted while the console transmits. This reduces the chance of received audio feeding back into the microphone. It does not affect received network traffic, logs, recordings, patch forwarding, or what the cards show.

---

# Tones Menu

## Toneboard

Opens a window of custom tone buttons grouped by tab. See [Alert Tones](04-Alert%20Tones.md).

## QCII and DTMF Presets

Open the generated tone presets.

## Custom Tones & Announcements

Manages custom alert tones, their tabs and toolbar buttons, and timed announcements. See [Alert Tones](04-Alert%20Tones.md).

---

# Network Menu

## FNE Connections

Shows each system's address, peer ID, console RID, and state, and connects or disconnects it. A lock marks a connection that uses transport encryption.

For systems configured with `syncRadioAliases: true`, **Sync Aliases** refreshes the FNE's RID alias list without restarting the connection. **Aliases** shows the sync status and alias count. Automatic refresh also runs after connecting; failures retain the previous list. See **Configurations > RID Aliases** for FNE and codeplug requirements. **Sync Radio Aliases** in this menu refreshes every connected system at once.

## Encryption Keys

Shows the keys the open codeplug uses and whether each is loaded, and requests missing ones. See **Configurations > Encryption Keys**.

## Console Log

Shows recent Console and FNECore log messages. Filter them by level or text, and use **Copy** to put the shown lines on the clipboard. The shortcut is **Ctrl+L**.

---

# Help Menu

## DVM Console Help

Opens this documentation. The shortcut is **F1**.
