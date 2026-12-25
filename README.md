Built on Hierarchy 2.

Tested in an avatar project with VRChat SDK 3.10.7 and Unity 2022.3. The hierarchy also has icons for the Worlds SDK.

<img src="Docs/hierarchy.png" width="345"> <img src="Docs/parameters.png" width="465">

# Added features
Includes additional features for VRChat (VRC).

- Changed according to the default icon of VRC SDK.
- Icons for newer components: VRC Raycast, VRC Constraints, Head Chop, Station, Spatial Audio, Per-Platform Overrides, Impostor, and the components of the Worlds SDK.
- Objects connected to the Physics Bone component are also displayed.
- Objects used by VRC Raycast (origin and result), VRC Constraints (target) and Head Chop are also displayed.
- Components that are not active can be checked through icons.
- Component icons are also changed when Object Active is turned off.
- Fixing issues caused by a null component

## Expression Parameters inspector
Replaces the inspector of VRC Expression Parameters in avatar projects.

- Bit width, signed / unsigned and lerp duration of SDK 3.10.6, together with the range and precision they leave.
- **Save Bits** compares every parameter with the values your menus, animators and drivers really use and lists what can be smaller. Nothing changes until you apply it.
- Shows which parameters come from a Raycast, Contact, PhysBone or face tracking, and which ones no animator uses.
- Warns about values that get cut off, duplicate or empty names, built-in names and exceeding 256 bits.
- Search, filters, picking a parameter from the avatar, adding from a controller, merging assets, and editing several rows at once.

<img src="Docs/save-bits.png" width="345">

With an older SDK the bit width, sign and lerp options are left out, because those versions do not have them.

# Installation
Import the `.unitypackage` from [Releases](https://github.com/MissingE/hierarchy-2-for-vrc/releases). Your settings are kept when you update.
If you moved the `Hierarchy 2` folder somewhere else, delete it before you import a new version.

Settings are in `Edit > Project Settings > Hierarchy`. To go back to the previous parameter inspector, turn off `Parameter Inspector` there.

# Upcoming features
- Objects connected to the dynamic bone component are also displayed.
- Allows you to use the wheel when dragging assets.

# Additional feature requests
Please contact us through the issue tracker.
