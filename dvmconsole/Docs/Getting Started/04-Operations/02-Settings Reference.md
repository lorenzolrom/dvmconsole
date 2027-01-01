# Settings Reference

This page lists the console's menus and what each command does. An item ending in "..." needs something from you first, such as a file or a radio ID.

# Save and Close

Buttons do the same in every window.

- **Save** (**Enter**) keeps the window open and shows **Saved** in green, or in red why it could not save. The Codeplug Editor saves with **Ctrl+S** instead of Enter.
- **Close** (**Esc**) closes the window. If something in it is not saved, Console asks first: save it, close without saving, or stay. Quitting asks the same.
- While you are transmitting, **Esc** releases PTT and leaves the window open. Press it again to close the window.
- Deleting, resetting and importing settings ask first, and **Enter** never confirms them.

---

# File Menu

## New, Open and Edit Codeplug

**Open Codeplug** opens a `.yml`, `.yaml` or `.json` codeplug, or a `.zip` exported with its setup. You can also drag the file onto the console window. **Open Recent** lists the codeplugs you have opened, the last used first, and can move one to the Recycle Bin.

Console works on its own copy, so your file is never changed. The file is checked before the open codeplug is replaced. If it cannot be loaded, the codeplug you had open stays in use.

**New Codeplug** and **Edit Codeplug** open the Codeplug Editor. See [Codeplug Creation](../03-Configurations/01-Codeplug%20Creation.md).

## Reload and Close Codeplug

**Reload Codeplug** (**Ctrl+R**) reconnects to every FNE system, and reads the file the codeplug was opened from again if it has changed. The current tab and the selected resources stay as they were. **Close Codeplug** disconnects and returns to the start screen.

Console asks first when reloading, closing, opening another codeplug or quitting would cut off your own transmission, a tone or a patch.

A channel with an unknown mode is loaded as receive-only, and an invalid DMR slot becomes slot 1. The console lists each one after loading.

The console opens the last codeplug when it starts. If there is none, it opens `codeplug.yml` or `codeplug.json` from the console folder when that file exists.

## Export Codeplug

Saves the open codeplug as a file, or as a `.zip` with its setup, with or without passwords.

## Import / Export Settings

Moves saved preferences between machines without copying `UserSettings.json`, for everything or for selected zone tabs. Importing for selected tabs leaves other resources and groups alone. An invalid or failed import leaves the existing settings unchanged.

The transfer file is a portable JSON file. You can choose which categories to export or import, including:

- console layout, widget positions, region frames, and hidden and reordered zone tabs
- audio routing and volumes
- TAR configuration
- patch and multi-select group state
- custom alert tones
- the clocks of Clock Manager
- startup restore state
- user preferences
- Event History window preferences
- PTT keybinds and selectable encryption state

Press `Ctrl+A` in the transfer window to select all categories and zone tabs.

To share only part of a console layout, enable **Limit transfer to selected zone tabs** and check the zones you want to include. Zone-scoped transfers only include resource/tab-scoped data, such as resource positions, per-resource volume/routing, TAR settings, selectable encryption state, selected resources, web streams, tone presets, timed announcements, and patch/multi-select memberships for those resources.

Global settings are intentionally skipped during a zone-scoped transfer so an imported file does not overwrite the other console's window size, global audio devices, clocks, PTT keys, theme, startup behavior, or unrelated tabs.

During a zone-scoped import, a patch is left unchanged if some of its current members are not selected and the imported patch has a different one-way source or direction. Console lists the patches it skipped. To replace one, select the zones of all its current members and import again.

On import, only the selected categories are replaced. The console reloads the current codeplug/widgets after import so layout and routing changes take effect immediately.

## Show Console Folder

Opens the folder that holds the console's own files: its settings, and the codeplugs it keeps in `Configurations`.

---

# Settings Menu

## Audio Settings

Microphone, speakers, and Receive Boost. See **Audio Settings** for details.

## PTT Keybinds

Sets five single-key PTT keys and whether they work while the console is in the background. PTT keys are off while this window is open, also after **Save**. Green follows the Ctrl + left-click primary resource; blue, amber, violet, and cyan each key one resource. Several keys can be held at once. See [Console Operation](01-Console%20Operation.md) for selection and release behavior.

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
**Radio > RX muted by GPIO - click to unmute**. Input actions are suspended while this window is open, also after **Save**.

One-shot actions require release and another press, with a five-second cooldown
per action shared across inputs. Holding a switch never repeats an action, and
presses during cooldown are ignored, not queued. PTT and momentary RX mute are exempt.

Release switches after startup, reconnect, or configuration changes before using
them. Disconnecting the controller releases its PTT requests without releasing
other PTT sources. Relay-only v1 firmware remains supported, without switch inputs.

**Optional hardware:** See [DVMConsole - GPIO Relay & Light Tower](https://makerworld.com/en/models/3862581-dvmconsole-gpio-relay-light-tower#profileId-4469149) on MakerWorld for the printable enclosure files, bill of materials (BOM), and PDF build guide. Use **Test relay** to check each light before assigning triggers.

## Clock Manager

Controls the optional clocks shown in the top-right toolbar area. Up to eight clocks can be enabled.

Each clock has:

- an enable/disable checkbox
- a UTC offset, such as `UTC+00`, `UTC-05`, or `UTC+09`
- a preset box color for visual grouping

The window also controls the shared clock display format:

- `Use 24-hour time`
- `Show seconds`

Clock settings are saved and restored on startup. Enabled clock slots, UTC offsets, colors, 12/24-hour mode, and seconds display are all sticky user preferences.

## Talkgroup Audio Recorder Configuration

Chooses the recording folder and which talkgroups are recorded. See **Configurations > Talkgroup Audio Recorder**.

## Toggle Push To Talk Mode

When enabled, a click on PTT keys up and the next click ends the transmission. When disabled, hold PTT to transmit. Off by default, and saved.

## PTT Follows Patch

When enabled, PTT on a resource in an enabled patch transmits on everything the patch would forward its calls to. Off by default, and saved. See **Configurations > Groups and Patching**.

## Talk Permit Tone

Plays a short tone on this computer when keying up. It is not transmitted.

## Mute RX Audio While Transmitting

When enabled, local speakers are muted while the console transmits. This reduces the chance of received audio feeding back into the microphone. It does not affect received network traffic, logs, recordings, patch forwarding, or what the cards show.

## Retain Patch State on Startup

Turns on the patches that were on when the console last closed. Patch members are always kept. Off by default.

## Restore Selected Channels On Startup

Selects the channels that were selected when the console last closed. Selected encrypted resources request their keys shortly after their FNE connects. Turned off, the console starts with nothing selected and default volumes.

## Reset Settings

Clears the saved window layout, card positions, audio routing, selected channels, and other preferences. Codeplugs are not changed, and the ones that are not open keep their own card positions, patches and tones. It cannot be undone, so export the settings first.

---

# View Menu

## Event History

Opens the list of calls, pages and console events. The shortcut is **Ctrl+Y**. See [Console Operation](01-Console%20Operation.md).

## Go to Tab

Lists the tabs. **Ctrl+1** to **Ctrl+9** go to the first nine.

## Tab Manager

Shows, hides, and reorders tabs. Changes apply at once.

- Clear a tab's box to hide it. Hidden zones move behind the **More** tab. Their resources and web streams stay off, but their layout and settings are kept. One tab always stays visible.
- Drag a tab to move it, or select it and press **Alt+Up** or **Alt+Down**. **Reset Order** returns to the codeplug's order and asks first.

You can also right-click a tab and choose **Hide Tab** or **Show All Tabs**.

## Select Widgets to Display

Shows or hides the channel cards, system status, and alert tones on the tabs.

## Lock Widgets

Prevents cards and status widgets from being moved and makes region frames click-through. The shortcut is **Ctrl+Shift+K**.

### Region Frames

Turn off **View > Lock Widgets**, right-click the tab background, and choose **Draw Region**. Drag a rectangle around the area to label, then enter a name and choose a color. Leave a little room above the cards for the label. Press **Esc** or right-click to cancel drawing.

Drag the label to move only the frame. Drag the bottom-right handle to resize it. Drawing, moving, and resizing snap to the same 5-unit grid as resource cards. Right-click the label to edit or delete the frame.

To move frames and cards together, left-drag from empty space across the frame labels and cards you want. Right-drag a highlighted card to move the selection as a block. The frame interior does not count toward selection, and cards inside a frame are not automatically included. Frames do not affect patching or transmission.

Frames are saved by tab name in **Console Layout** and are included when transferring selected zone tabs. Each codeplug has its own frames.

## Fit Channel Display to Window Size

Scales each tab down so that everything on it fits the window. Turned off, a tab scrolls to every card on it. Card positions do not change.

## Reset Tab Layout

Puts the current tab's cards back in a grid. Console asks first, because it cannot be undone.

## Snap Event History To Window

Keeps the Event History at the bottom of the main window.

## Dark Mode

Toggles the app theme. Dark mode is the default for new settings; your saved theme preference is restored on startup.

## Select and Remove User Background

Chooses or removes a picture behind the cards.

## Always on Top

Keeps the console above other windows.

---

# Radio Menu

## Groups

Opens the Groups window. The shortcut is **Ctrl+G**.

## Release All PTT

Ends every transmission started by PTT, including group PTT. Patches keep forwarding, and tones keep playing. The shortcut is **Esc**. A PTT key or switch that is still held down has to be released before it transmits again.

## Clear All Emergencies

Stops the emergency alarm and the flashing cards and tabs. Same as **Clear Emergency** on the toolbar. See [Console Operation](01-Console%20Operation.md).

## Select All on Tab and Deselect All on Tab

Select or deselect every resource on the current tab. The shortcuts are **Ctrl+Shift+A** and **Ctrl+Shift+D**.

## Page, Radio Check, Inhibit, and Uninhibit Subscriber

Open one window for all four commands. See [Console Operation](01-Console%20Operation.md).

## RX Muted by GPIO

Shown only while a Console GPIO switch mutes receive audio. Click it to unmute.

---

# Tones Menu

## Toneboard

Opens a window of custom tone buttons grouped by tab. See [Alert Tones](04-Alert%20Tones.md).

## QCII and DTMF

Open the generated tone presets.

## Manage Custom Alert Tones

Manages custom alert tones, their tabs and toolbar buttons, and timed announcements. See [Alert Tones](04-Alert%20Tones.md).

---

# Tools Menu

## FNE Connection Manager

Shows each system's address, peer ID, console RID, and state, and connects or disconnects it. A lock marks a connection that uses transport encryption.

For systems configured with `syncRadioAliases: true`, **Sync Aliases** refreshes the FNE's RID alias list without restarting the connection. **Aliases** shows the sync status and alias count. Automatic refresh also runs after connecting; failures retain the previous list. See **Configurations > RID Aliases** for FNE and codeplug requirements. **Sync Radio Aliases** in this menu refreshes every connected system at once.

## Talkgroup Audio Recorder Viewer

Lists saved recordings. The shortcut is **Ctrl+Shift+Y**.

## Encryption Keys

Shows the keys the open codeplug uses and whether each is loaded, and requests missing ones. See **Configurations > Encryption Keys**.

---

# Help Menu

## Debug Logs

Shows recent Console and FNECore log messages. Filter them by level or text, and use **Copy** to put the shown lines on the clipboard. The shortcut is **Ctrl+L**.

## Documentation

Opens this documentation. The shortcut is **F1**.

## About

Shows version and project information.
