# Groups and Patching

Patch groups and multi-select groups are managed from the Groups window.

Open it from:

```
Radio > Groups
```

Groups are defined in the codeplug. You assign members in the app.

---

# Patch Groups

A patch group forwards audio between member resources.

Use a patch group when traffic received on one member should be repeated to other members in the group.

Patch groups have two separate pieces of state:

- membership
- active/on-off state

Membership can exist while the patch is disabled.

---

# Patch Enable/Disable

Each patch group has an enable/disable control in the Groups window.

When a patch is disabled:

- members stay assigned
- patch forwarding is inactive
- channel cards can still show that the resource belongs to a patch

When a patch is enabled:

- patch forwarding can occur between members
- member card indicators show the active patch icon

Patch members are always sticky across restart.

Patch active state only restores on startup when:

```
Settings > Retain Patch State on Startup
```

is enabled.

If that setting is off, patches start disabled after restart even though members remain assigned.

---

# Two-Way Patch

When **One-Way** is off:

- Patch Mode: Two-Way
- All members can transmit and receive.

In this mode, any listed member can become the active patch source. Audio received from the active source can be forwarded to the other members.

---

# One-Way Patch

**One-Way** only sets the direction. The patch forwards once **Patch Enabled** is on too.

When **One-Way** is on:

- Patch Mode: One-Way
- First listed member is the source.
- All following members receive audio.

Member order matters.

```
Member 1 = Source
Members 2+ = Destinations
```

If the wrong member is acting as the source, remove and re-add members in the desired order.

Only member 1 is ever the source. If it is on a hidden tab, or the open codeplug does not have it, the patch forwards nothing until it is back or you choose another source. The window says why. If the codeplug does not have member 1, the **Make ... the Source** button removes it and makes the next member the source.

---

# Multi-Select Groups

A multi-select group is a manual PTT tool.

It lets the console transmit to multiple member resources at the same time using **Multi-Select PTT**.

Unlike a patch group, a multi-select group does not forward received audio between members.

Use multi-select when you want to key several resources together from the console.

---

# Editing Members

To edit a group:

1. Open **Radio > Groups**.
2. Select a patch or multi-select group tab.
3. Click **Edit Members**.
4. Drag resources from the main console into the group member list.
5. Remove members from the list if needed.
6. Click **Stop Editing**.

Patch edit mode is temporary.

Important behavior:

- Closing the Groups window automatically stops edit mode.
- PTT is blocked while patch edit mode is active to avoid conflicting transmit state.
- Switching group tabs exits edit mode for the previous group.

---

# Group PTT

Each group has a transmit button:

- **Patch PTT**
- **Multi-Select PTT**

Click the button to start group transmit. Click again, or press **Esc**, to stop.

The console includes a short transmit tail after de-key so final audio frames are not clipped before call end signaling is sent.

---

# PTT Follows Patch

Turn on **Settings > PTT Follows Patch** to make PTT on a resource follow its enabled patches. It is off by default.

- **Two-way patch:** PTT on any member transmits on every member.
- **One-way patch:** PTT on member 1 transmits on every member. PTT on the others transmits only on themselves.
- **Several patches:** PTT transmits on every patch the resource would forward its calls to.

The PTT button shows the Patch PTT icon when it covers a patch, and so does Push To Talk for the primary resource. Hover over it for the patch names.

Important behavior:

- It applies to the card's PTT button, PTT keys, Push To Talk, and GPIO PTT inputs.
- Only selected members transmit. RX-only members never do. A member with cards on two tabs transmits if either is selected; deselect both to leave it out.
- A member that cannot transmit says why on its card, and the others still go out. An analog member needs a moment after its last call ends before it can transmit again.
- Releasing PTT ends the whole transmission. In toggle mode, clicking any transmitting member ends it.
- If the patch or this option is turned off, or a member is removed, during a transmission, those members stop and the resource you pressed stays keyed. New members join at the next press.
- A resource with cards on two tabs transmits once, until PTT is released on both. If one card is set to protected and the other to clear, the second is refused with `TG IN USE`.
- Pages, channel markers, and tones sent to armed resources still go only to the resources you choose. An alert tone sent with nothing armed goes where Push To Talk would, patch included.

---

# Card Icons

Resource cards show top-right indicators for patch or multi-select membership.

Common meanings:

- `patch_edit_off.png`: resource belongs to a disabled patch, or to a one-way patch whose source is hidden or missing
- `patch_edit_on.png`: resource belongs to an enabled patch, and both sends to and receives from its enabled patches
- `patch_source_on.png` (arrow up): resource is the source of its enabled one-way patches
- `patch_destination_on.png` (arrow down): resource only receives from its enabled one-way patches
- `msel_inactive.png`: resource belongs to a multi-select group

If a resource belongs to both a patch and a multi-select group, the multi-select indicator takes priority in the card indicator area.

---

# Persistence Summary

| Item | Persists by default | Notes |
| --- | --- | --- |
| Patch members | Yes | Always sticky |
| Patch enabled state | No | Only sticky when Restore enabled patches is enabled |
| Multi-select members | Yes | Managed from the Groups window |
| Edit mode | No | Clears when editing stops or the Groups window closes |

---

# Usage Tips

- Use patch groups for cross-resource receive forwarding.
- Use multi-select groups for console-originated group transmit.
- Keep one-way patch member order obvious.
- Disable a patch instead of removing members when you want to keep the setup for later.
