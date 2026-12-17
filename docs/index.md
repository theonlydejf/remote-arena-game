# Remote Arena Game

Remote Arena Game is a classroom programming arena. Students write C# or Python clients that control agents in an authoritative multiplayer game.

## Learn and use

- [Get started](getting-started.md) with the server and student SDKs.
- Follow the [student tutorials](tutorials/index.md), with C# and Python examples.
- Use the [teacher guide](tutorials/teacher.md) to prepare a classroom game.
- [Set up a server](server-setup.md), issue student codes, and configure deployment.
- Read the [architecture and game rules](architecture.md).
- Explore the [Python SDK](python-sdk.md).
- Browse the generated C# API reference from the site navigation, starting with [`GameClient`](xref:RemoteArenaGame.Client.GameClient).

## Install the SDKs

```sh
dotnet add package RemoteArenaGame.Client
```

```sh
python -m pip install remote-arena-game
```

Both clients communicate with the server over HTTP. The server validates every action and supplies the authoritative game state.

The site is built with DocFX. Package releases are published from version tags after the Python and both C# package versions are updated to match.
