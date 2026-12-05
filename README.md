# NewVirtualSerial

Virtual serial port pairs and loopback ports for Windows: new setup tools (setupc / setupcn / setupg /
setupgn) for the com0com driver.

A rewrite of the setup and configuration tools of [com0com](https://sourceforge.net/projects/com0com/) 3.0
in C# (.NET 10) by **Big Mouse**. **The driver itself is unchanged** (com0com.sys/.inf/.cat in `driver/`).

> **A hobby project — built for fun, use at your own risk.** It comes with no warranty of any kind
> (see the license). Installing drivers changes your system; try it on a machine you don't mind fixing.

> **Unofficial project.** com0com (virtual serial port pairs / null-modem emulator) is developed by
> Vyacheslav Frolov. This repository is a third-party rewrite of its setup tools (setupc / setupg) and is
> not affiliated with the original author. The driver binaries and driver sources come from the original
> project without any modification.

| Path | Contents |
|---|---|
| `src/Com0com.Core` | Core library: feature-by-feature port of the original `setup/*.cpp` (SetupAPI / CfgMgr32 / msports / newdev P/Invoke) |
| `src/setupc` | `setupc.exe`: **identical usage** to the original setupc (commands, options, output format, help, interactive mode, message boxes, exit codes) |
| `src/setupcn` | `setupcn.exe`: command line tool with a new syntax (noun verb, JSON output, console prompts, loopback ports, see below); also runs the loopback service |
| `src/setupg` | GUI `setupg.exe`: replica of the original setupg window (Avalonia, UI built in code, calls the core library directly) |
| `src/setupgn` | GUI `setupgn.exe`: new, simple window for port pairs and loopback ports (Avalonia) |
| `tests/Com0com.Core.Tests` | Dependency-free tests (parameter parsing/formatting, COM names, wildcards, ...): `dotnet run --project tests/Com0com.Core.Tests` |
| `driver/` | Signed driver released by the original project (com0com 3.0.0.0, x64), copied to the output on build; the files must stay byte-for-byte identical (signature check) |
| `src_orig/` | Original project sources (including the driver in `sys/` and the original setup), extracted from the original CVS repository with `tools/rcs_head.py`; kept for reference and to satisfy the GPL source requirement |
| `tools/system-test.ps1` | End-to-end test against the real driver (requires admin; temporarily installs and removes test port pairs) |
| `tools/make-icon.ps1` | Regenerates the application icons (`src/*.ico`, 16-256 px) |

**Rule of thumb:** `setupc` and `setupg` stay as the originals were; everything new goes into `setupcn`
and `setupgn`.

## Picture
<img width="840" height="605" alt="image" src="https://github.com/user-attachments/assets/377261ed-1b53-4302-9773-8a34d773efed" />
<img width="942" height="677" alt="image" src="https://github.com/user-attachments/assets/7078725a-82a4-497d-b7c7-f1cbb143a40b" />

## Build

```powershell
./build.ps1                      # run tests + publish to .\dist (nothing needs to be installed on the target)
./build.ps1 -FrameworkDependent  # small build (a few hundred KB) that needs the .NET 10 Desktop Runtime on the target
```

The version is the UTC build time, `year.month.day.HHmm` without leading zeros (e.g. `26.11.20.1526`,
`26.1.5.930`); `build.ps1` stamps all programs and the installer with the same value
(`setupcn version` and the GUI's About box show it).

Default output:

| File | Build | Size |
|---|---|---|
| `setupc.exe` | Native AOT (native code) | about 1.7 MB |
| `setupcn.exe` | Native AOT (native code) | about 2.5 MB |
| `setupg.exe`, `setupgn.exe` | Native AOT (Avalonia) | about 15 MB each |
| `libSkiaSharp.dll`, `libHarfBuzzSharp.dll`, `av_libglesv2.dll` | native libraries shared by both GUIs | about 18 MB in total |

Copy the whole `dist/` directory (including the driver files) to the target machine. For command line use
only, `setupc.exe` (or `setupcn.exe`) plus the driver files is enough. setupgn needs `setupcn.exe` next to
it for loopback ports (the loopback service runs setupcn).

The build machine needs the .NET 10 SDK and the Visual Studio "Desktop development with C++" workload
(used by the Native AOT linker).
Target platform: Windows 10/11 x64 (a 32-bit process can't install drivers on 64-bit Windows).

## Installer

```powershell
./build.ps1 -Installer     # also builds release\NewVirtualSerial-setup-<version>-x64.exe (Inno Setup 6/7)
```

The installer (English / Simplified Chinese, Windows 10/11 x64, admin) does what the original
NSIS package did:

- copies the files to `Program Files\NewVirtualSerial` and runs `setupc preinstall`, `update`, `infclean`;
- optionally installs a port pair: `COM# <-> COM#` (Windows picks free COM numbers, default) and/or
  `CNCA0 <-> CNCB0`, and a loopback port `COM#` (with the loopback service); the COM# pair and the
  loopback port are selected by default; on upgrades nothing is
  added, and a running loopback service is stopped while the files are replaced and started again;
- creates Start menu shortcuts: "NewVirtualSerial" (setupgn), "NewVirtualSerial (classic)" (setupg) and
  a command prompt (optionally a desktop shortcut for setupgn);
- `/SILENT` / `/VERYSILENT` installs run `setupc --silent`.

The setupc output is written to `setup.log` in the installation directory.
**Uninstalling removes only what this package installed.** The loopback service and the loopback ports are
always removed. The com0com driver and all port pairs are removed too (like the original uninstaller's
`setupc uninstall`) only if this package installed the driver and no original com0com installation is
present; otherwise they are kept, so an original com0com keeps working. The installer records on its first
installation whether the driver was already there (`HKLM\Software\NewVirtualSerial\DriverPreinstalled`);
`setupcn uninstall-package --dry-run` shows what uninstalling would do.

The product was called **NewVirtualCOMPair** before. The installer upgrades such an installation in place (same
folder): the loopback service `NewVirtualCOMPairLoopback` is replaced by `NewVirtualSerialLoopback`, the loopback
list moves from `HKLM\SOFTWARE\NewVirtualCOMPair` to `HKLM\SOFTWARE\NewVirtualSerial`, and the old shortcuts are
removed. The loopback ports keep working; the new tools also read the old list until the service is replaced.

## setupc (original-compatible)

Same usage as `setupc.exe` of the original com0com 3.0, so existing scripts keep working, for example:

```
setupc install PortName=COM5,EmuBR=yes -
setupc --silent install 5 * *
setupc change CNCA0 EmuBR=yes,EmuOverrun=yes
setupc list
setupc remove 0
setupc busynames COM?*
```

See `setupc help` for the full reference. Questions are shown as Windows message boxes (none with
`--silent`); exit code 0 = success, 1 = failure.

## setupcn (new syntax)

```
setupcn list                               list all port pairs
setupcn add -a COM5 -b COM6                install a pair COM5 <-> COM6
setupcn add 3                              install CNCA3 <-> CNCB3
setupcn add -a COM# -b COM#                let Windows (Ports class) assign the COM numbers
setupcn set CNCA0 PortName=COM10 EmuBR=yes change parameters (separate several with spaces or commas)
setupcn set CNCA0 RealPortName=COM12       rename a COM# port
setupcn reset CNCA0 EmuBR                  reset a parameter to the driver default (no parameter = all)
setupcn show CNCA0                         show all parameters of a port (including defaults)
setupcn rm 0 5-9                           remove port pairs (rm all: every pair, asks first)
setupcn driver install|update|reload|preinstall|uninstall|clean
setupcn enable | disable
setupcn names busy COM?*                   names already in use
setupcn names friendly [--update]          show/update device friendly names
setupcn loopback add [COM9] [EmuBR=yes]    install a loopback port (default name COM#)
setupcn loopback add COM100 --count 20     install COM100-COM119 in one go
setupcn loopback list | rm <n|name>|all    list / remove loopback ports
setupcn loopback service install|uninstall|start|stop|status
setupcn help [params|examples]             help; "examples" includes a mapping from the original commands
```

Global options: `-s/--silent` (for scripts, never asks), `-w/--wait [+]seconds`, `--json`, `--detail`,
`--inf-dir <dir>`, `--no-update`, `--no-fnames`, `-o/--output <file>`.
Run without arguments for an interactive shell.

Port names: with the new tools (`setupcn add -a COM5`, `setupcn loopback add COM9`, setupgn) a `COM<n>`
port is installed as `COM#` and then renamed to `COM<n>`, so it is listed under **Ports (COM & LPT)** in
Device Manager like a real port. `-a PortName=COM5` keeps the original behaviour (the port is listed
under "com0com - serial port emulators"), as setupc and setupg do.

Removing many pairs at once (`rm 10-59`, `loopback rm all`, or several rows selected with Ctrl/Shift-click
or Ctrl+A in setupgn) releases all loopback ports from the service in one step and then removes the pairs
one by one, about a quarter of a second each.

Serial ports of other drivers (USB adapters, built-in ports, modems) can be scanned too, including hidden ones:
devices installed before but not plugged in now, whose COM numbers stay taken, and COM numbers reserved in the
COM port database without any device:

```
setupcn serial                              list them all (no admin rights needed)
setupcn serial remove hidden unused         remove hidden devices, release unused numbers (asks first)
setupcn serial remove COM20                 remove the hidden device that had COM20
```

Connected devices are never removed. A hidden device is removed the way `devcon remove @<instance id>` does
it (SetupAPI DIF_REMOVE, global scope), with SetupAPI calls every Windows 10 has; devcon and pnputil are not
needed. Progress is shown per entry, and the work can be stopped half way (Ctrl+C in setupcn, Cancel or Esc in
setupgn): what was removed by then stays removed, the rest is left alone. In setupgn the same is under
**Scan ports** (multi-select).

Exit codes: 0 success, 1 failed/cancelled, 2 usage error, 3010 success but a reboot is required.

Read-only commands (list / show / names busy / names friendly / loopback list) work without admin rights;
commands that change something must be run from an elevated prompt. setupg and setupgn ask for admin
rights (UAC) on start.

## Loopback ports

A loopback port behaves like a real port with a loopback plug: what an application sends comes back to
it, RTS drives CTS, and DTR drives DSR and DCD. Useful for testing serial software without a second
program.

```
setupcn loopback add COM9      (or "Add loopback" in setupgn)
```

How it works: the driver only connects the two ports of a pair, so a loopback port is a pair whose
port A is the one applications open, and whose port B is hidden:

- **control lines** are looped back by the driver itself: port A gets `cts=lrts,dsr=ldtr,dcd=ldtr`;
- **data** is written back by the **NewVirtualSerial Loopback** Windows service (`setupcn loopback
  service-run`, automatic start): it keeps the hidden port B (`HiddenMode=yes`) open and sends back
  everything it receives. The service is installed and started by `loopback add` if needed.

Notes:

- While the service isn't running, the control lines are still looped but data is lost.
- The service releases a port when Windows wants to restart or remove it (parameter changes, removing the
  pair, even from setupc or setupg) and opens it again only after Windows has finished, so this doesn't
  need a reboot.
- `EmuBR=yes` on port A makes the data come back at the port's baud rate; otherwise it is immediate.
- The loopback ports are listed in `HKLM\SOFTWARE\NewVirtualSerial\Loopback`; the service logs to
  `%ProgramData%\NewVirtualSerial\loopback.log`. `setupcn loopback run` echoes in the foreground
  instead of the service (for testing).

## Differences from the original

- `setupc` keeps the original usage; the tool with the new noun/verb syntax is `setupcn`
  (see `setupcn help examples` for the mapping from the original commands). The setupc message boxes are
  titled "Setup for NewVirtualSerial" (original: "Setup for com0com").
- setupg replicates the original window (pair tree, mirrored options, pin map with drag-to-wire and
  double-click inverters, changed values in blue) using Avalonia, and calls the core library directly instead
  of running setupc. Additions: hovering a pin highlights its wires, and the context menu of the pair tree has
  driver maintenance, a log window and About.
- setupgn and loopback ports are new (see above).
- Adding a pair with setupcn or setupgn installs the driver on the new pair only (`DiInstallDevice`).
  The original updates the driver of every pair (`UpdateDriverForPlugAndPlayDevices`), which restarts all
  existing pairs and gets slower with every pair (about 10 s with 10 pairs; now under 1 s). setupc keeps
  the original behaviour.
- Before adding a COM# port, setupcn and setupgn put the Ports class INF (comport.inf) into the driver store
  if it is missing (e.g. after an uninstall); otherwise the port gets no driver (device problem code 28).
  The original relied on its installer having run `preinstall`; setupc still does.
- In silent mode, when the requested pair number is already in use, installation continues with another
  number (the original fails).
- Uninstalling deletes the driver files listed in the INF directly from `%SystemRoot%\System32\drivers`.
- When a reboot is required: `setupc` shows the system reboot prompt like the original; `setupcn` exits
  with 3010; the GUI asks whether to restart now.

## License

Copyright (c) 2026 Big Mouse.

This project is licensed under the **GNU General Public License v3.0 or later**, see [LICENSE](LICENSE).

- The core library is a port of the original com0com `setup/*.cpp` (a derivative work). The original is
  licensed "GPL v2 or (at your option) any later version", which allows this rewrite to use GPL v3 or later.
- The com0com driver in `driver/` and the original sources in `src_orig/` are
  Copyright (c) 2004-2012 Vyacheslav Frolov and remain under their original license,
  GPL v2 or later (see `src_orig/license.txt`).
- Avalonia (MIT) is referenced via NuGet.

### Additional term (GPL v3 section 7(b))

For the code written for this rewrite (everything outside `driver/` and `src_orig/`), the following
additional term applies under section 7(b) of the GNU GPL v3:

> Conveyed copies and modified versions must preserve the author attribution
> **"NewVirtualSerial by Big Mouse"** in the About dialog of the GUI (or an equivalent place shown to the
> user) and in the README or other documentation that accompanies the program.
