# Maintainer release guide

## Publish a package release

Package publication starts when a `vX.Y.Z` tag is pushed. Before tagging:

1. Update `project.version` in `pyproject.toml`.
2. Update `<Version>` in both `RemoteArenaGame.Core.csproj` and `RemoteArenaGame.Client.csproj`.
3. Update the version in `web/package.json` and `web/package-lock.json`.
4. Ensure the versions exactly match the tag, for example `0.2.0` and `v0.2.0`.
5. Merge the changes and push the tag to the repository.

The workflow runs the .NET and Python tests, packages both NuGet SDK projects and the Python sdist/wheel, then publishes them. It stops before publishing if the versions differ or any release tests fail. NuGet publication skips already-published versions; PyPI versions are immutable and must be new.

### GitHub publisher configuration

- **NuGet:** Add an environment named `nuget` and an environment secret named `NUGET_USER` containing the nuget.org profile name that owns the policy (not an email address). Configure a [NuGet Trusted Publishing policy](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing) for owner `theonlydejf`, repository `remote-arena-game`, workflow filename `publish-packages.yml`, and environment `nuget`. The policy must allow pushing both `RemoteArenaGame.Core` and `RemoteArenaGame.Client`, including new packages for the first release.
- **PyPI:** Configure Trusted Publishing for the `remote-arena-game` project with owner `theonlydejf`, repository `remote-arena-game`, workflow filename `publish-packages.yml`, and GitHub environment `pypi`. For a new project, use a pending publisher with the exact project name `remote-arena-game`.

Both registries use GitHub OIDC; no long-lived API key is needed. Use the `nuget` and `pypi` environments for approval rules if releases should require maintainer review, and ensure deployment restrictions allow the release tag.

## Build GitHub Release attachments locally

Install .NET 10, Python 3.10+, Node.js as specified in `web/package.json`, npm, and `zip`. Create a Python virtual environment (or use an existing one), install the Python build tool, and restore web dependencies:

```sh
python3 -m venv .venv
.venv/bin/python -m pip install build
npm --prefix web ci
PYTHON=.venv/bin/python ./build-release.sh
```

The script runs the .NET and Python tests, builds the C# example, and creates the attachments in `release/vVERSION/attachments/`. Use `--output DIRECTORY` for another new output directory; the script refuses to overwrite an existing one, including an incomplete output from a failed run.

Upload the files from `attachments/` to the GitHub Release: portable server and console ZIPs, the C# SDK DLL ZIP, the production web frontend ZIP, the DocFX site ZIP, examples ZIP, both NuGet packages, and the Python wheel and source distribution. The server requires ASP.NET Core Runtime 10; the console requires .NET Runtime 10. Start them with `dotnet RemoteArenaGame.Server.dll` and `dotnet RemoteArenaGame.ConsoleVisualizer.dll`, respectively. The web build uses same-origin API requests unless `VITE_ARENA_API_URL` is set when running the script; serve it behind a reverse proxy for the API and SignalR as described in [server setup](server-setup.md).

For a standalone C# project, extract `remote-arena-csharp-sdk-vVERSION.zip` into its `lib` directory and reference both DLLs in the project file. The XML files provide IntelliSense documentation. The project requires the .NET 10 SDK:

```xml
<ItemGroup>
  <Reference Include="RemoteArenaGame.Client">
    <HintPath>lib/RemoteArenaGame.Client.dll</HintPath>
  </Reference>
  <Reference Include="RemoteArenaGame.Core">
    <HintPath>lib/RemoteArenaGame.Core.dll</HintPath>
  </Reference>
</ItemGroup>
```

The C# example in the examples ZIP references the SDK project in a source checkout; replace its `ProjectReference` with these DLL references to build it separately.

All three package versions must match; the script names attachments from the Python package version. It builds documentation using the pinned DocFX tool and restores that tool if needed. The unpacked application publish directories remain alongside `attachments/` for inspection.

## Publish the DocFX site

The `Publish documentation` workflow builds the conceptual guides and generated C# API reference on pull requests to `main`. A push to `main` builds and deploys the site to GitHub Pages. In repository settings, choose **Settings → Pages → Build and deployment → GitHub Actions**.

To build the site locally:

```sh
dotnet tool restore
dotnet build RemoteArenaGame.slnx
dotnet tool run docfx docs/docfx.json
```

The repository's `global.json` selects the latest installed .NET 10 SDK feature band, including in GitHub Actions.

The generated site is `docs/_site/`; generated API YAML is `docs/api/`. Both directories are ignored by Git.
