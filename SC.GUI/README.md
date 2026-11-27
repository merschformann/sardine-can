# SardineCan UI

This project contains a UI for experimenting with problem instances and the
implemented algorithms: generate or load instances, solve them with the
different methods and inspect the solutions in 3D.

![SardineCan UI](../Material/Screenshots/gui.png)

## Run

Download the build for your platform from the
[latest release](https://github.com/merschformann/sardine-can/releases/latest),
or run it from source with the [.NET 10 SDK](https://dotnet.microsoft.com/download):

```bash
dotnet run --project SC.GUI
```

The UI is built with [Avalonia](https://avaloniaui.net/), the 3D view with
[Aquarium](https://github.com/merschformann/aquarium) (OpenGL 3.3 / OpenGL ES 3.0).

## Usage

- **Toolbar:** load / save / generate an instance, choose the method and solve
  it (F5; "Fast" skips improvement, tetris handling and best fit), cancel (Esc),
  validate the shown solution, fit the view (F) and save snapshots (PNG, OBJ,
  STL).
- **3D view:** left drag rotates, right drag pans, the wheel zooms, a click
  selects a piece or container (details in the info panel), a double click fits
  the view.
- **Setup panel:** instance generator, settings (constraints, heuristic
  parameters, drawing, exports), evaluations and an orientation overview.

Ctrl+B / Ctrl+I / Ctrl+L show or hide the setup panel, the info panel and the
log.
