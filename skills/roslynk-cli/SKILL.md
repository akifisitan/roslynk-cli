---
name: roslynk-cli
description: Use roslynk-cli through the shell for semantic inspection, diagnostics and edits of .cs, .razor and .cshtml solution files.
---

Run `roslynk-cli --instructions` for the running server's workflow and follow it. Discover tools with `roslynk-cli --help` and parameters with `roslynk-cli <tool> --help`.

Pass each argument as `--parameter value` using its exact name. Use an absolute solution path for `--solutionId`. For nested arrays, multiline code or shell-sensitive strings, send the complete argument object as JSON on stdin with `roslynk-cli <tool> --input -`.

Read stdout even on failure. If a write loses its connection, inspect the target before retrying. If the daemon is unreachable, report the connection problem to the user.
