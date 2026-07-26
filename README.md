# input-mcp

An MCP server that gives Claude a mouse and keyboard — clicks, drags, scrolls, typing, and key
chords — **behind a native approval dialog that the model cannot answer**.

Windows only. Written in C# on .NET 9. Designed to pair with
[screenshot-mcp](https://github.com/brunolm/screenshot-mcp): that one is the eyes, this one is the
hands, and both speak the same virtual-desktop pixel coordinates, so a point read off a screenshot
can be clicked directly.

## Consent model

**Input is off until you turn it on, and it turns itself back off.**

Every action tool refuses outright while disabled — no dialog, no interruption, just a clear error
saying input is disabled. A server you have not enabled never nags you.

To turn it on, Claude calls `input_enable`, which raises **one** native dialog stating the purpose,
the duration, and any action cap. It defaults to **Deny**: on the timeout, on Escape, and on the
window being closed. Once you approve, actions run for that window with **no further prompting** —
30 minutes by default, 8 hours maximum. `input_disable` revokes it instantly, and it expires on its
own regardless.

The window lives in memory only, so a restarted server comes back **disabled** rather than silently
holding access.

Everything is appended to an audit log at `%LOCALAPPDATA%\input-mcp\audit.log`, including refusals.

### Why a dialog rather than a prompt rule

Instructions to a model are guidance, not enforcement. A dialog is out-of-band: it is drawn by this
process, and every input tool is serialized behind the same lock that shows it, so no synthetic
click can reach a pending confirmation.

### What this is not

**This is defense-in-depth, not a security boundary.** Any agent that can already run shell commands
on your machine can synthesize input directly, without going through this server. The value here is
that it makes intent explicit, prevents *accidental* input, and leaves an audit trail — not that it
constrains a genuinely adversarial local process.

The real boundary is your MCP client's permission system. Pair this with rules that force a prompt,
for example in Claude Code's `settings.json`:

```json
{
  "permissions": {
    "ask": ["mcp__input__input_enable"]
  }
}
```

Gating `input_enable` alone is the point: it is the only tool that grants anything, so one rule
covers the whole surface without a prompt on every click.

## Tools

| Tool | What it does |
|---|---|
| `input_click` | Click at a point or in place; left/right/middle, single/double/triple |
| `input_move_mouse` | Move the pointer without clicking |
| `input_drag` | Press, move, release — sliders, selections, drag-and-drop |
| `input_scroll` | Wheel scroll, vertical or horizontal |
| `input_type_text` | Type literal text into the focused window |
| `input_press_keys` | A key or chord: `enter`, `ctrl+s`, `alt+tab`, `ctrl+shift+escape` |
| `input_enable` | Ask the user to grant control for N minutes (default 30, max 480) |
| `input_disable` | Revoke control immediately |
| `input_status` | Whether control is on and for how long, plus cursor, focused window, desktop bounds — read-only |

Coordinates are virtual-desktop pixels and may be negative on multi-monitor setups. The process
declares itself per-monitor DPI aware, so a scaled display is addressed in real pixels.

## Install

```powershell
git clone https://github.com/brunolm/input-mcp.git
cd input-mcp
dotnet publish src/InputMcp -c Release -o publish
claude mcp add input --scope user -- "<repo>\publish\input-mcp.exe"
```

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

## Notes

- Elevated windows ignore input from a non-elevated process. `SendInput` reports the failure and the
  tool surfaces it rather than silently doing nothing.
- Ctrl+Alt+Del cannot be synthesized by design; Windows reserves it.
- `INPUT_MCP_UNSAFE_AUTO_APPROVE=1` disables the dialogs. It exists for automated testing, prints a
  warning on stderr, and marks every audit entry as auto-approved. Do not set it in a real
  registration.
- Issue input actions **one at a time**. The MCP SDK handles requests concurrently, so a client that
  fires several tool calls in parallel can have them execute out of order — which matters a great
  deal when the order is click-then-type. The consent lock serializes execution but does not impose
  an ordering.
- Anything on screen is input to the model. A malicious page or document can try to talk it into
  actions you did not intend — keep the enabled window short when working near untrusted content,
  and read the dialog rather than reflexively approving.
