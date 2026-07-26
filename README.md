# input-mcp

An MCP server that gives Claude a mouse and keyboard — clicks, drags, scrolls, typing, and key
chords — **behind a native approval dialog that the model cannot answer**.

Windows only. Written in C# on .NET 9. Designed to pair with
[screenshot-mcp](https://github.com/brunolm/screenshot-mcp): that one is the eyes, this one is the
hands, and both speak the same virtual-desktop pixel coordinates, so a point read off a screenshot
can be clicked directly.

## Consent model

Nothing is ever synthesized without a human saying yes.

**By default, every single action raises its own dialog** showing exactly what is about to happen —
the action, the focused window, the cursor position, and for typing, the full text. It defaults to
**Deny**: on the timeout, on Escape, and on the window being closed.

For a genuine multi-step task, `input_arm` asks once to cover a bounded batch. That request is
itself a dialog stating the purpose, the time limit, and the action cap — approving it skips the
per-action prompt for that window only. `input_disarm` revokes it instantly; it also expires on its
own.

Everything is appended to an audit log at `%LOCALAPPDATA%\input-mcp\audit.log`, including denials.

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
    "ask": [
      "mcp__input",
      "mcp__input__input_click",
      "mcp__input__input_type_text",
      "mcp__input__input_press_keys",
      "mcp__input__input_arm"
    ]
  }
}
```

## Tools

| Tool | What it does |
|---|---|
| `input_click` | Click at a point or in place; left/right/middle, single/double/triple |
| `input_move_mouse` | Move the pointer without clicking |
| `input_drag` | Press, move, release — sliders, selections, drag-and-drop |
| `input_scroll` | Wheel scroll, vertical or horizontal |
| `input_type_text` | Type literal text into the focused window |
| `input_press_keys` | A key or chord: `enter`, `ctrl+s`, `alt+tab`, `ctrl+shift+escape` |
| `input_arm` | Ask once to cover a bounded batch of actions |
| `input_disarm` | Revoke a batch approval immediately |
| `input_status` | Cursor, focused window, desktop bounds, consent state — read-only, never prompts |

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
- Anything on screen is input to the model. A malicious page or document can try to talk it into
  actions you did not intend — keep approvals per-action when working near untrusted content, and
  read the dialog rather than reflexively approving.
