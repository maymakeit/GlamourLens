# Local-only endpoint, Display Actions and mod reload, fixed plugin allowlist

GlamourLens listens only on `127.0.0.1`, requires a generated bearer token in the `Authorization` header (never in the URL), rejects any request carrying an `Origin` header, requires an exact `Host`, and sends no CORS headers. This deliberately breaks browser-based and tunnelled MCP clients (including the ChatGPT app); only Claude Code and Codex CLI on the same machine are supported.

It has no Game Actions at all, not even behind a toggle: the code to chat, act, move, equip or buy does not exist, so no setting or bug can enable it. Other plugins are called only through a fixed list of named IPC endpoints, never a generic "call IPC" tool.

Actor writes require the fitting-room slot (442), the same address from the Try On view and object table, and a distinct local player. The caller cannot supply an actor. Version checks restrict Glamourer and Customize+ writes to the inspected identity mappings. Only appearance fields from saved designs are forwarded, excluding linked designs and associated mods. Customize+ uses a temporary profile on the special actor with player inheritance disabled. Simple Heels data is read only and the vertical adjustment uses the preview actor directly.

Penumbra.ReloadMod.V5 is a separate global reload action for one installed directory. It uses the same blocking conditions as Display Actions.

## Consequences

- Adding a browser client, remote access or any Game Action means superseding this ADR, not flipping a setting.
- Owned answers ignore retainers and alts even though Allagan Tools knows them; widening that is a scope change.
