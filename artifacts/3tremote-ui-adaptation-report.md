# 3TREMOTE interface adaptation — 2026-11-05

Recovery checkpoint: `3tview-before-3tremote-ui-13b5558`.

## Reference and implementation

The operator supplied `3TREMOTE.7z`. Its WinForms reference interface lives in
`EZLIB/EZVIEWER/Home/Forms/FormMain.Designer.cs` and
`EZLIB/EZVIEWER/Library/Controls/FormMainControl.designer.cs`.
Only selected source and bitmap files were extracted into ignored `.tools` for
inspection. No archived executable, networking implementation or project build
was executed or imported.

The WPF main window now follows the reference's paired local/partner panels,
central separator, top toolbar, blue/light palette and bottom server status.
The supplied `Logo3TSoft.png` is included as `Assets/Reference3TSoft.png`.
The product remains 3TView. Existing settings, diagnostics, quality selection,
password visibility/rotation confirmation, explicit consent, disconnect and
privacy-safe history remain available. History is initially collapsed.

New profiles default to the reference's light appearance. Existing persisted
theme selections are honored. The dark variant remains available. Removing the
global TextBlock foreground setter allows button labels to inherit their button
foreground correctly, including white text on the blue primary button.

## Actual validation

- Release WPF build via `dotnet test`: PASS.
- Desktop regression suite: **53 passed, 0 failed, 0 skipped** after final edits.
- Compared old/new XAML: all **13 command bindings** and **23 automation IDs**
  retained; password-change event retained.
- Real WPF XAML loading, layout and bitmap rendering: PASS at 760/880 DIP widths,
  both light and dark. Images inspected; overflow remains scrollable.
- The isolated layout harness used an explicitly offline, unregistered state.
  It did not enroll a device, launch the media engine, capture the desktop or
  approve a session. Its initial anonymous read-only fixture caused a TwoWay
  binding exception; corrected to writable fixture properties and all four runs
  then passed. This was a harness issue, not a product authentication result.
- `git diff --check`: PASS.

Reproduce the maintained suite from the repository root:

```powershell
& .\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
```

Raw visual checks are local ignored files `.tools/reference-ui-{light,dark}-{760,880}.png`.
Only the interface changed; native media/server regression suites and physical
remote sessions were not rerun for this UI-only milestone. Existing physical
network and resource-retention limitations remain open. No installer has been
rebuilt for this change, and existing running/installed applications were not
replaced.
