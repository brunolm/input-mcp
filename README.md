# input-mcp

An MCP server that gives Claude a mouse and keyboard on Windows — clicks, drags, scrolls, typing,
and key chords.

Written in C# on .NET 9. Designed to pair with
[screenshot-mcp](https://github.com/brunolm/screenshot-mcp): that one is the eyes, this one is the
hands, and both speak the same virtual-desktop pixel coordinates, so a point read off a screenshot
can be clicked directly.

## Tools

| Tool | What it does |
|---|---|
| `input_click` | Click at a point or in place; left/right/middle, single/double/triple, optionally repeated; `holdMs` holds the press for apps that ignore instant clicks |
| `input_move_mouse` | Move the pointer without clicking, jumping or travelling there over several steps |
| `input_drag` | Press, move, release — sliders, selections, drag-and-drop |
| `input_mouse_down` / `input_mouse_up` | Press or release a button on its own, for custom holds and multi-step drags |
| `input_scroll` | Wheel scroll, vertical or horizontal |
| `input_type_text` | Type literal text into the focused window |
| `input_press_keys` | A key or chord: `enter`, `ctrl+s`, `alt+tab`, `ctrl+shift+escape` |
| `input_status` | Cursor position, focused window, desktop bounds, guard state — read-only, never sends input |
| `input_resume` | Re-arm the input tools after the user's touch halted them |

**Key chords** take modifiers `ctrl` / `shift` / `alt` / `win` plus one key: `enter`, `tab`, `esc`,
`space`, `backspace`, `delete`, `insert`, arrows, `home`, `end`, `pageup`, `pagedown`, `f1`–`f24`,
or any single character. Single characters resolve through the keyboard layout of the **focused
window**, so punctuation follows that layout rather than a hardcoded US map.

A character the layout only reaches with a modifier held gains that modifier automatically: on a US
layout `ctrl+?` sends ctrl+shift+`/`, and an AltGr character such as `²` on ABNT2 sends ctrl+alt+`2`.
Letters and digits are exempt, because there the chord names the key and not the character: `ctrl+S`
means ctrl+s, and `ctrl+1` reaches the 1 key even on AZERTY, where `1` is itself a shifted character.
The tool's reply names the combination that actually went out, implied modifiers included.

## Coordinates

Virtual-desktop pixels, matching what screenshot-mcp reports. They may be negative on multi-monitor
setups — a display left of the primary starts at a negative X. Values outside the desktop are
clamped rather than rejected.

The process declares itself per-monitor DPI aware, so a scaled display is addressed in real pixels.
Note that a tool reading the cursor from a **non**-DPI-aware process (including a plain PowerShell
session) will report a different number on a scaled monitor — that reader is wrong, not this one.

## Stopping a run

Touch the mouse or press a key and every input tool halts until it is armed again. That is the way
out of a long sequence — you do not have to reach the client that started it, which is the one thing
that is hard to do while something else is driving the pointer.

Telling your input from the server's is an equality check, not a guess. Every event this process
sends carries a signature in `dwExtraInfo`; the low-level hooks watching the system compare against
it, so the server never trips over its own clicks.

`input_click` takes a `repeat` and `input_move_mouse` takes `steps`; both re-read the halt between
every iteration rather than only on the way in. A one-shot call is over in milliseconds, so checking
once as it starts is enough; anything repeated runs for as long as it is told to, and a stop signal
that only landed at the start would be useless.

A halt surfaces as a tool error, and one raised partway reports how far it got — `Stopped after 54 of
1000 clicks` — so an interrupted sequence is never mistaken for a finished one.

A halt only latches while input is actually being synthesized — within `INPUT_MCP_GUARD_ACTIVE_MS` of
the last injected event. Outside that window you are just using your computer, and halting would only
strand the next request.

| Variable | Default | Effect |
|---|---|---|
| `INPUT_MCP_GUARD` | on | Set to `off` to disable the guard |
| `INPUT_MCP_GUARD_ACTIVE_MS` | 3000 | How long after injected input a touch still counts as an interruption |
| `INPUT_MCP_GUARD_MOVE_PX` | 8 | Pointer drift under this many pixels is desk noise, not a deliberate grab |

`input_status` reports the guard state and keeps working while halted, since it never sends input.
`input_resume` clears the halt.

## Install

```powershell
git clone https://github.com/brunolm/input-mcp.git
cd input-mcp
.\publish.ps1
claude mcp add input -- "<repo>\publish\input-mcp.exe"
```

`publish.ps1` wraps `dotnet publish src/InputMcp -c Release -o publish` and reports what it replaced.
It earns its keep on the *second* publish: a connected server holds `publish\input-mcp.exe` open, so
the script names the process and stops rather than failing on an opaque file lock. Disconnect the
`input` server in your client first, or pass `-Force` to have the script stop it. Either way,
reconnect afterwards — the client goes on running the old build until it relaunches the executable.

Or in an MCP client config file:

```json
{
  "mcpServers": {
    "input": {
      "command": "C:\\path\\to\\input-mcp\\publish\\input-mcp.exe"
    }
  }
}
```

There is no built-in confirmation step. [Stopping a run](#stopping-a-run) is an opt-out stop rather
than an opt-in gate, so it costs nothing until the moment you need it. If you would rather be asked
first, gate it at the client — in Claude Code, `"permissions": { "ask": ["mcp__input"] }` prompts
before any tool from this server runs.

## Notes

- **Issue input actions one at a time.** The MCP SDK handles requests concurrently, so a client
  firing several tool calls in parallel can have them execute out of order — which matters a great
  deal when the order is click-then-type.
- **Keystrokes go out one key event per `SendInput` call, with a pause between.** Batching a whole
  string into one call looks faster and is wrong: the receiving app resolves the scan code
  asynchronously, so a batched run arrives as the final character repeated, and pairing keydown with
  keyup in a single call intermittently yields a character replaced by a later one (`ABC` → `BBC`).
  Raise `INPUT_MCP_STEP_DELAY_MS` (default 12) for an app that still drops or mangles keystrokes.
- Elevated windows ignore input from a non-elevated process. `SendInput` reports the failure and the
  tool surfaces it rather than silently doing nothing.
- Ctrl+Alt+Del cannot be synthesized; Windows reserves it.
