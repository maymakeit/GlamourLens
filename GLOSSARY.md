# GlamourLens

A Dalamud plugin that lets a local AI assistant read the Owner's glamour and location state and show things on the Owner's own screen, without ever changing anything on the game server.

## Language

### Actions

**Display Action**:
Something the AI may make the game client show only to the Owner, such as opening Try On or setting the map Flag. It sends nothing to the server and is undone by closing the window.
_Avoid_: Command, mutation

**Game Action**:
Anything that changes server-side state or is visible to other players: chat, `<flag>` posts, using actions, moving, equipping, applying glamour plates, buying. GlamourLens has no Game Actions.
_Avoid_: Mutation, write

**Owner**:
The person playing on this machine, whose Character GlamourLens reads. There are no other users.
_Avoid_: User, player

### Glamour

**Item**:
An object from the game's Item sheet, identified by its item ID.

**Slot**:
A place on a Character's body where one Item is equipped, such as Head, Body or Ring. A Character has two Ring Slots.

**Glamour**:
The Item a piece of gear is made to look like, which can differ from the Item that provides its stats.
_Avoid_: Mirage, transmog

**Dye**:
A colour applied to a piece of gear's appearance. An Item has up to two Dye channels.
_Avoid_: Stain (the game's data term)

**Current Look**:
What the Owner's Character is visibly wearing right now: each Slot's Glamour if it has one, otherwise the Item, with Dyes.
_Avoid_: Outfit, appearance

**Gearset**:
One of the Owner's saved in-game gearset slots, with its Items, Glamours and Dyes per Slot. Several can exist per Job.
_Avoid_: Loadout, build

**Glamour Dresser**:
The in-game storage of Items held for glamour use.
_Avoid_: Dresser box, glamour chest

**Armoire**:
The in-game storage of special Items (event and seasonal gear) that can be taken out for glamour.
_Avoid_: Cabinet (the game's data term)

**Owned**:
An Item is Owned when the logged-in Character has it equipped, in the Glamour Dresser or in the Armoire. Retainers and other Characters never count.

**Design**:
A saved Glamourer outfit of the Owner's, whose appearance GlamourLens may apply only to the separate Try On actor.
_Avoid_: Preset, outfit

**Previewable**:
Whether Try On can show an Item on the Owner's Character, given the Item's race and gender locks. Job and level do not limit glamour use.
_Avoid_: Equippable

**Try On**:
The game's own window that shows the Owner's Character wearing Items they choose, with Dyes.
_Avoid_: Preview (in ffxiv-mcp that is a picture from the Lodestone), fitting room

**Snapshot**:
An image of the Try On window alone, cropped from the game's screen and returned to the AI.
_Avoid_: Screenshot (implies the whole screen), Preview

### Map

**Place**:
A named location from the game's data, such as an Aetheryte, NPC or landmark, resolved to a zone and map coordinates.
_Avoid_: Location, POI

**Flag**:
The Owner's single map marker. Setting it replaces the previous Flag.
_Avoid_: Waypoint, marker

**Position**:
The Owner's Character's current zone and map coordinates.
_Avoid_: Location
