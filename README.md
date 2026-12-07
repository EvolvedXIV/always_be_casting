# Always Be Casting

See the GCD time you lose, live and after every fight.

A [Dalamud](https://github.com/goatcorp/Dalamud) plugin for FINAL FANTASY XIV that measures the time lost between
your GCDs in duties ("always be casting").

**In development.** Nothing to install yet.

## Building

Needs the .NET 10 SDK and a Dalamud installation (`~/.xlcore/dalamud/Hooks/dev` on Linux, or set `DALAMUD_HOME`).

```bash
dotnet build AlwaysBeCasting.sln -c Release
```

```bash
dotnet test AlwaysBeCasting.Tests -c Release
```

The plugin is `AlwaysBeCasting/bin/x64/Release/AlwaysBeCasting/latest.zip`.

Releases are made with the **Release** workflow (see the comment at the top of `.github/workflows/release.yml`).
