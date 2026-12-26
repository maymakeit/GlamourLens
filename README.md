# GlamourLens

A Dalamud plugin that lets Claude Code or Codex CLI **on this computer** check glamours and
flag your map. It can also reload a Penumbra mod globally. It never changes anything on the game
server. Vocabulary: [GLOSSARY.md](GLOSSARY.md). Why it is built this way: [ADR 0001](docs/adr/0001-local-only-display-only.md).

## Install

In Dalamud settings, open Experimental, add this URL under Custom Plugin Repositories,
enable it and save. Open `/xlplugins`, search for GlamourLens and install it.

```
https://raw.githubusercontent.com/maymakeit/GlamourLens/main/repo.json
```

Disable any development copy first. Use only one copy at a time.

## Development

With the .NET 10 SDK and Dalamud API 15 development files installed, run
`dotnet build src/GlamourLens -c Release`. Add the absolute path to
`src/GlamourLens/bin/Release/GlamourLens.dll` under Dev Plugin Locations in
Dalamud's Experimental settings. Enable GlamourLens under Dev Tools.

## Use

- `/glens` opens the window (status, token, port, idle timeout). `/glens on`, `/glens off`, `/glens status`.
- It **starts off every launch** and turns itself off after 30 idle minutes.
- Every Display Action shows a Dalamud toast ("AI: Try On → …"); every request, accepted or refused, goes
  to the Dalamud log tagged `[GlamourLens]`.

## Tools

| Tool | Kind | What |
|---|---|---|
| `get_current_look` | read | What you're wearing: Item, Glamour, Dyes per Slot |
| `list_glamour_plates` | read | Nonempty saved plates with slot names and dyes. Open Glamour Plates once if unloaded. |
| `list_gearsets`, `get_gearset` | read | Saved gearsets with Glamours and Dyes (never equips) |
| `get_position` | read | Zone, map coordinates, current Flag |
| `find_items` | read | Search equippable Items (English + client language) |
| `check_owned` | read | Equipped / Glamour Dresser / Armoire on this Character, with source |
| `list_glamourer_designs` | read | Saved design names and UUIDs |
| `try_on` | display | Pins Items and Dyes in Try On. Clears first unless `add` |
| `try_on_design` | display | Pins a Glamourer Design in Try On and lists missing pieces |
| `set_map_flag` | display | Flag a place or zone+x/y and open the map; returns the old Flag |
| `snapshot_try_on_angles` | display | Ordered, labeled 200% PNGs with automatic placement and view restoration |
| `snapshot_try_on` | display | PNG cropped to Try On. Allows selected combat HUD elements |
| `list_penumbra_mods` | read | Find installed directories by name or substring |
| `reload_penumbra_mod` | global reload | Reload one exact installed directory from disk for every collection using it |
| `redraw_try_on` | display | Reopen the current preview with its items and dyes. Resets camera and pins the outfit |
| `list_customize_profiles`, `get_customize_templates` | read | Get Customize+ profiles and template summaries by profile UUID or active Try On actor |
| `get_simple_heels` | read | Local player default offset and temporary override status |
| `preview_try_on_effects` | display | Apply one appearance, temporary profile/template or vertical offset to the open fitting room |
| `adjust_try_on_view` | display | Zoom, pan, reset, resize, move or automatically position the Fitting Room |
| `rotate_try_on` | display | Turn the Try On view by a signed relative angle in degrees (−360 to 360) |
| `inspect_try_on_effects` | read | Compare player and preview gear and body fingerprints, head and root scales, and vertical draw offsets within one plugin session |
| `clear_try_on_effects` | display | Revert the preview’s Glamourer state and release the temporary profile and offset |

Use `try_on_design` with a Glamourer design name or UUID to fetch its current equipment and dyes.
It skips non-item customizations. After editing mod files, use `list_penumbra_mods`, then
`reload_penumbra_mod` with the returned directory, then `redraw_try_on`. Reloading can affect
the live character when assets load again. Redraw only rebuilds Try On and can leave a partial
preview if interrupted.

### Multi-angle screenshots

Call `snapshot_try_on_angles` with `{}` for front, side (90°) and back, or
`{"angles":[45,90,135,225,270,315]}` for both sides and all four three-quarter views.
Supply 1–12 absolute angles from −360° to 360° measured from front. Fractional angles
are supported. The response includes a summary and labeled PNGs in request order.

Mix numbers and objects to inspect several details without accumulating camera changes.
Numbers keep the starting view. Each object starts from the game's default framing with
the specified absolute `angle`. Omitted `tilt`, `zoom`, `panX` and `panY` default to zero.
For example, this captures the full outfit, collar, side and lower-back detail.

```json
{
  "angles": [
    {"angle": 0},
    {"angle": 0, "zoom": -7, "panY": -90},
    {"angle": 90, "tilt": 15},
    {"angle": 180, "zoom": -5, "panY": 25}
  ]
}
```

Zoom ranges from −20 to 20 and each pan axis from −500 to 500. Negative zoom moves in.
Positive panX shifts the outfit right and positive panY shifts it up.
Before the first object shot, GlamourLens measures the current zoom using a small camera
drag and two reference zoom levels. This includes manual zoom and pan. The preview
may move briefly during measurement. Leave the camera alone until the batch finishes.
Set `tilt` from −30° to +30°. Positive values look down from above and negative
values look up from below. Try On supports vertical panning by hand. To simulate a
vertical camera angle, GlamourLens temporarily rotates only the fitting-room model
around its feet. The background stays fixed. The batch restores and checks the starting
orientation, pan and window bounds. Numeric angles keep the starting framing.

Both screenshot tools wait up to 35 seconds for a draw-ready fitting-room character with a
loaded skeleton and pose. They check that the same model is ready on the capture frame.
An unavailable model prevents capture. A detail check rejects blank-looking previews before PNG encoding. Numeric angles preserve the current zoom, pan and tilt. The tool automatically places the 200% window for each angle and
rechecks screenshot restrictions on the capture frame. Other display actions are refused
during capture. Leave the window open throughout. Cleanup restores rotation, position and
scale on the same preview even if an image fails. A closed or replaced preview is left alone.

### Inspect outfit details

Call `adjust_try_on_view` with no arguments to read the window and screen dimensions.
Save `x`, `y` and `windowPercent` and pass all three back to restore the previous layout.
Coordinates are the top-left corner in game pixels. To move directly, pass `{"x":100,"y":100}`.
Resizing keeps the corner anchored unless the window needs to move inward to stay on screen.

For a large screenshot pass `{"windowPercent":200,"autoPlace":true}` without coordinates.
This finds a nearby spot that avoids foreground HUD where possible and always respects
the screenshot blocklist. If there is no suitable space the previous layout is restored.
The actual capture checks for overlaps again because HUD elements can change.

Pass `{"reset":true,"zoom":-9,"panY":70,"windowPercent":100}` for a
waist-level close-up. Use `snapshot_try_on` to check the result. Negative zoom moves in,
positive zoom moves out. Positive panX moves the outfit right and positive panY moves it up.
Camera adjustments are relative and the game limits their travel.

Use `{"reset":true}` for default framing and rotation. Restore the original window size by
passing the saved `windowPercent` separately or in the same call. Resizing changes the
entire panel and can cause other HUD elements to overlap the screenshot.

### Fitting-room effects (experimental)

Open Try On first. Use `preview_try_on_effects` once per effect, in this order.

1. Pass `design` from `list_glamourer_designs`. Glamourer 1.7.1.3 receives equipment, bonus items,
   customization, parameters and materials. Linked designs and collection settings are excluded.
   Changes requiring a full model rebuild may be invisible because Penumbra skips screen actors.
2. In Customize+ 2.2.1.3 turn off **Apply Profiles in Try-On Window** to separate the fitting room
   from player profile lookup. This also changes how dye and plate previews inherit profiles.
   GlamourLens checks the saved setting without editing it. Pass `profile` from `list_customize_profiles`
   and optionally `template` from `get_customize_templates` to isolate one template. This replaces any
   existing temporary profile on the fitting-room actor. Reads use in-memory data.
   GlamourLens applies the template’s n_root scale to the separate preview model because
   Customize+ skips root scaling for special actors. Clearing restores the previous scale
   if the same model still has the applied value.
3. Pass `copySimpleHeels: true` to copy the player's current vertical offset, or `heels: 0.12`
   for a manual adjustment relative to the preview's starting offset. Simple Heels can override it.

Call `clear_try_on_effects` before closing or rebuilding the preview. It reverts the entire
fitting-room Glamourer state, including manual preview changes. On close the temporary profile
is removed by UUID. The plugin never redirects a missing preview to the live actor. A successful
request does not verify rendering. Check with `snapshot_try_on`.

Display and reload tools are refused in combat, cutscenes, loading screens and when logged out.

Snapshots can include the separate target effects panel and target cast bar,
player status effects, Limit Break, content and job gauges,
hotbars, cross hotbars, duty actions, HP/MP, cast and experience bars, the objective tracker and the
main scenario guide (including quest text). The [exact HUD allowlist](src/GlamourLens.Core/Game/Rect.cs)
does not hide these elements. Chat, social lists, target names, maps,
currency, mail and inventory windows block capture even behind Try On.
Other foreground windows also block capture.

## Endpoint

`http://127.0.0.1:18790/mcp`, Streamable HTTP with JSON responses (no SSE). Refused: any `Origin`
header, any `Host` other than `127.0.0.1:18790`, a missing/wrong bearer token, `?token=` in the URL,
non-POST, non-JSON. No CORS headers are ever sent.

Copy the token from `/glens` into the local client's bearer-token setting.
Keep it out of source control, screenshots and chat. For Codex, set
`GLAMOURLENS_TOKEN` in the environment before starting the client and register the endpoint.

```bash
codex mcp add glamourlens --url http://127.0.0.1:18790/mcp --bearer-token-env-var GLAMOURLENS_TOKEN
```

## Verification

- `dotnet test tests/GlamourLens.Tests` — endpoint guard over real sockets (no token, wrong token,
  Origin, wrong/duplicate Host, token in URL, GET, text/plain, unknown Game Action names), protocol,
  map math, name matching, PNG, Snapshot overlap policy, and a **source audit** that fails if the plugin
  ever contains chat/action/equip/memory-write calls or an IPC call outside the IPC allowlist.
- Browser test (2026-12-18): a page on another origin in headless Floorp tried four fetches (JSON,
  JSON with a leaked valid token, two `no-cors` simple requests). All four were refused with 403 at the
  endpoint before any tool ran. `tools/DevHost` runs the real endpoint with fake tools for this.

### In-game checklist

1. `/glens on` → toast; `claude mcp get glamourlens` shows Connected.
2. Ask for your current look and a gearset; check Dyes and Glamours are right.
3. Use `try_on` with a dyed top and skirt. Check both pieces stay visible together, then
   add shoes with `add: true` and check all three slots. Start a fresh preview with
   `add: false` and verify the previous pieces clear. Repeat with `try_on_design`.
4. Try a female-only item on a male Character (or vice versa) → reported not Previewable.
5. `check_owned` on something in your Dresser, with Allagan Tools on, then off.
6. `set_map_flag` for an Aetheryte, an NPC, and zone+x/y → map opens; old Flag reported; coordinates match.
7. `snapshot_try_on` with the chat log away from Try On → PNG; drag chat over it → refused, names ChatLog.
8. Pull a training dummy → `try_on` refused "in combat"; reads still work.
9. Leave it idle 30 min (or set Idle minutes to 1) → turns off with a toast.
