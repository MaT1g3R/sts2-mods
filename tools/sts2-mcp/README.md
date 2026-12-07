# STS2 MCP (`sts2-mcp` + `Sts2McpBridge`)

Model Context Protocol (MCP) bridge and server for playing and verifying Slay the Spire 2 (`sts2`).

## Architecture

- **`bridge/` (`Sts2McpBridge`, .NET 9)** — In-process STS2 mod loaded via `[ModInitializer]` that pumps actions onto Godot's main thread and exposes a length-prefixed JSON IPC endpoint over Unix domain sockets (or loopback TCP `49100` by default) authenticated with a per-launch random hex token. TCP ports `49000` (`SlayTheRelicsExporter`) and `33771` (STS2 multiplayer) are rejected.
- **`server/` (`sts2-mcp`, Go)** — Standalone MCP server speaking stdio or Streamable HTTP to MCP clients and bridging requests to `Sts2McpBridge`.
- **`verify-suite/`** — Zero-dependency Python 3 automated verification suites for mods in this repository.

## `play` vs `verify` Boundary & Profile 3 Isolation

`sts2-mcp` and `Sts2McpBridge` enforce a strict mode boundary at startup:

| Aspect | `--mode play` (default) | `--mode verify` |
|---|---|---|
| Intended use | Fair-play AI runs / assistance | Automated mod verification & debugging |
| Save profile | Standard active profile | **Restricted to Profile 3 (`--profile 3`)** |
| Exposed tools | Gameplay, combat/map/shop/event actions, fair-play state, catalogue/preview lookups | All `play` tools plus `dev_*` launch, cheat, jump, SceneTree, UI interaction, screenshot, log, and invariant tools |
| Hidden state (RNG, unseen draw order) | Redacted | Accessible for verification |
| Visual indicator | None | Verify HUD badge in top-right corner |

Passing `--mode play` when connected to a `verify` bridge (or vice versa) rejects mode-mismatched operations (`mode_match: false`).

## Configuration

### CLI Flags (`sts2-mcp`)

- `--mode` — `play` (default) or `verify`
- `--http` — Listen on Streamable HTTP (e.g. `127.0.0.1:49101`); uses stdio when omitted
- `--socket` — Override Unix domain socket path for `Sts2McpBridge`
- `--tcp` — Override loopback TCP address for `Sts2McpBridge` (ports `49000` and `33771` forbidden)
- `--token` — Override bridge auth token file path
- `--game-dir` — Override Slay the Spire 2 installation directory
- `--log-path` — Override `godot.log` path

### Bridge Environment Variables (`Sts2McpBridge`)

- `STS2_MCP_MODE` — `play` or `verify` (overridden by `--sts2-mcp-mode=<mode>`)
- `STS2_MCP_IPC_PORT` — Loopback TCP IPC port (`49100` default; `49000` and `33771` forbidden)

## Building, Installing & Running

From the repository root:

```bash
# Build Go server, .NET 9 bridge, and bridge unit test project
make mcp-build

# Run C# bridge/reflection tests and Go server tests
make mcp-test

# Deploy Sts2McpBridge to <game>/mods/ and install ~/.local/bin/sts2-mcp
make mcp-install

# Hot-deploy Sts2McpBridge into Sts2DevTools/dev-mods/
make mcp-hot-deploy

# Run Streamable HTTP server in fair-play (127.0.0.1:49101) or Profile-3 verify (127.0.0.1:49102)
make mcp-play
make mcp-verify

# Override transport to stdio or custom port
make mcp-run MCP_MODE=verify MCP_STDIO=1
```

## MCP Client Configurations

After running `make mcp-install`, configure **one** server entry per workflow—either `sts2-play` (37 fair-play tools) **or** `sts2-verify` (62 tools, a strict superset of `sts2-play`). Avoid enabling both simultaneously in the same host session, as that duplicates all 37 `play` tools (99 tools loaded upfront) and wastes prompt context. Toggle servers at conversation boundaries rather than mid-conversation to preserve provider prompt caches.

### Antigravity (`~/.gemini/antigravity/mcp_config.json`)

Stdio (choose `play` for runs, or swap `"--mode", "play"` for `"--mode", "verify"` when developing/testing mods):

```json
{
  "mcpServers": {
    "sts2": {
      "command": "~/.local/bin/sts2-mcp",
      "args": ["--mode", "play"]
    }
  }
}
```

Streamable HTTP (pair with `make mcp-play` on `49101` or `make mcp-verify` on `49102`):

```json
{
  "mcpServers": {
    "sts2": {
      "serverUrl": "http://127.0.0.1:49101"
    }
  }
}
```

### Claude Code (`~/.claude.json` or `.mcp.json`)

```bash
# Stdio (enable one mode per project/session)
claude mcp add sts2 -- ~/.local/bin/sts2-mcp --mode play
# Or for Profile-3 mod development/testing:
claude mcp add sts2 -- ~/.local/bin/sts2-mcp --mode verify

# Streamable HTTP (when make mcp-play / make mcp-verify is running)
claude mcp add --transport http sts2 http://127.0.0.1:49101
```

### Cursor (`.cursor/mcp.json`)

```json
{
  "mcpServers": {
    "sts2": {
      "command": "~/.local/bin/sts2-mcp",
      "args": ["--mode", "play"]
    }
  }
}
```

Switch `--args` to `["--mode", "verify"]` for Profile-3 testing, or use Streamable HTTP via `"url": "http://127.0.0.1:49101"` / `"http://127.0.0.1:49102"`.

## Context, Caching & Code-Mode Best Practices

- **Static Capabilities & Caching Hints**: Tool and resource lists never mutate within a running `sts2-mcp` process (`tools.listChanged: false`, `resources.listChanged: false`), and `tools/list`, `resources/list`, and `sts2://knowledge/*` responses carry private session cache TTL hints (`ttlMs: 3600000`), while live state resources (`sts2://state/*`, `sts2://dev/*`) advertise `ttlMs: 0`.
- **Detail Levels & Compact Action Loops**:
  - Pass `detail: "names"` or `"summary"` on `lookup_catalogue`, and `detail: "paths"` or `"summary"` on `dev_inspect_scene_tree`, to keep large queries compact.
  - Pass `include_state: false` on mutating calls inside multi-step chains when intermediate state snapshots are not needed.
  - `capture_screenshot` omits inline base64 `ImageContent` by default whenever `output_path` is provided (`return_base64` defaults to `false`).
- **Typed Code-Mode Wrapper Generation**: Tools declare structured `outputSchema` definitions alongside `inputSchema` so programmatic tool-calling hosts can generate typed stubs without falling back to untyped `any` extraction.
- **Per-Call Authorisation for `verify` Mode**: Every tool publishes `ToolAnnotations` (`readOnlyHint`, `destructiveHint`, `openWorldHint: false`). Because `sts2-verify` exposes process lifecycle controls (`dev_launch_game`, `dev_shutdown_game`, `dev_restart_game`), hot reload (`dev_hot_reload`), file writes (`output_path`), and arbitrary `dev_console_exec`, sandboxed code-mode hosts should deny network access and apply per-call or scoped approval to destructive/mutating tools.

## Automated Mod Verification Suite (`verify-suite/`)

[`verify-suite/run_suite.py`](./verify-suite/run_suite.py) runs zero-dependency Python 3 verification suites against STS2 Profile 3 using `sts2-mcp --mode verify`:

```bash
# Offline unit tests for the MCP harness client (no game required)
make mcp-verify-mods-unit

# Run live verification suites for all repo mods
make mcp-verify-mods

# Run specific mod suite(s): fast_startup, calculator, run_history_plus, run_resumer, dev_tools
make mcp-verify-mods VERIFY_MODS=calculator,fast_startup

# Connect to an already running HTTP server instead of spawning stdio sts2-mcp
STS2_MCP_URL=http://127.0.0.1:49102 python3 tools/sts2-mcp/verify-suite/run_suite.py -v
```
