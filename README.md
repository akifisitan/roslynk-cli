# roslynk-cli

Run [Roslynk](https://github.com/mrpmorris/Roslynk) tools from a shell or OpenCode. Each command connects to the same local daemon, which keeps solutions loaded between calls.

## Quick start

Start `roslynk` in a separate terminal if the daemon isn't running. Even `--help` needs a live server. The default endpoint is `http://localhost:6502`. Set `ROSLYNK_URL` to use another loopback address.

With `roslynk-cli.exe` on your PATH, try an absolute solution path in PowerShell.

```powershell
roslynk-cli --help
roslynk-cli get_diagnostics --help
roslynk-cli get_diagnostics --solutionId C:/src/App.slnx --includeErrors --includeWarnings
```

Run `roslynk-cli --instructions` for the server's workflow. For complex arguments, pass the complete JSON object with `--input request.json` or pipe it to `--input -`.

## OpenCode

Copy [skills/roslynk-cli](skills/roslynk-cli) into your project's `.opencode/skills/` directory. Restart OpenCode after changing PATH or `ROSLYNK_URL`.

## Build for Windows x64

Install the .NET 10 SDK or newer and Visual Studio Build Tools with the Desktop development with C++ workload and Windows SDK.

```powershell
dotnet publish roslynk-cli.cs -c Release -r win-x64 -o artifacts/
```

Copy `artifacts/roslynk-cli.exe` to a directory on PATH. Only the EXE is needed.

## Exit codes

Read tool output on stdout and local errors on stderr.

- `0` means the call succeeded. Check diagnostic counts and individual batch results for errors.
- `1` indicates a tool, input or connection failure.
- `130` indicates cancellation.

Check disk state before retrying an interrupted write.
