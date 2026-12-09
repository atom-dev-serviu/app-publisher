# Standalone local configuration

The working directory (not the executable's location) is the default root.
Explicit --root selects a different existing local Windows directory. The
selected root owns its own .publisher/config.yaml; never search parent folders.

Create a template if the file does not yet exist:

```powershell
Set-Location C:\inetpub\Serviu3
.\app-publisher.exe config init
```

This creates the private .publisher directory if necessary and does not
overwrite an existing config. If that directory was manually created with a
different ACL, the command rejects it rather than changing permissions.

Example .publisher/config.yaml (adjust the actual paths):

```yaml
first-port: 45100
git-path: 'C:\Program Files\Git\cmd\git.exe'
node-path: '.publisher/Tools'
```

Git path may be omitted when normal executable lookup works. An explicit path
accepts git.exe or its immediate containing directory. Node path accepts
node.exe or its immediate directory, which must also contain npm.cmd. Use
absolute local drive paths or paths relative to the selected installation root.
No expansion of environment variables, no network share executable paths.
Use only trusted operator-managed tool binaries/directories: Publisher is
often elevated, and those executables will run with that identity.

```powershell
.\app-publisher.exe install endorsment v1.0.0.0-preview.1 Staging
.\app-publisher.exe install endorsment v1.0.0.0-preview.1 Staging --apply
.\app-publisher.exe init v1.0.0.0-preview.1 --first-port 45120
```

Precedence: explicit CLI option > config.yaml > ambient executable discovery
(for tools only). The first-port must come from CLI or YAML. The working
directory is the root only when --root is absent. CLI --git-path and --node-path
override the matching YAML values for that invocation. Apply/reconciliation,
composition, tag, environment, secrets, database choice and owner appsettings
remain explicit or separate. Config has only three scalar keys; unknown keys,
duplicate keys, nested structures, multiple documents and malformed YAML are
rejected. Single-quote Windows paths to avoid YAML escape sequences. A missing
file is valid, and previews do not create it.

Git acquisition uses the configured executable path; dotnet restore, build
and publish get the selected Node/npm and Git directories prepended to their
child PATH (not to Windows or the Publisher process). Explicit paths must
exist; configuration does not claim a specific version is compatible or
install missing tools. A project can still explicitly invoke a different tool.
If Node is not configured, no general Node prerequisite is inferred; backend
applications may not need it. Scope: standalone init/install, including source
inspection/reconciliation. Profile-based commands retain existing behavior.
