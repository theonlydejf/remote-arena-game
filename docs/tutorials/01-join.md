# 1. Connect and join a room

**Goal:** Create a `GameClient`, join a room and obtain your agent.
Complete the [setup](index.md) first.

## Find or create a room

Open the server address in your browser and sign in using your private
student access code. To join an existing room, ask its host for the room
code; enter it and select **Join room**. To host one, enter a room name and
select **Create room**.

![The room name, Create room button, room code field and Join room button highlighted.](../images/tutorial-room-choices.png)

The room page displays the room code at the top (1):

![Room page showing the room code and settings.](../images/tutorial-ready.png)

The **student access code** authenticates you and must remain private. The
short **room code** identifies the room and may be shared with participants.
The host can uncheck **Join as a player** before creating a room to observe
without occupying a player slot.

## Create the client

`GameClient` represents your identity and server connection. Provide the server
address, private access code and the display name to use in rooms. The client
authenticates on the first API call, not at construction. Do not put real
codes in source files or share them in screenshots.

# [C#](#tab/csharp)
```csharp
using GameClient client = new GameClient(serverUrl, studentCode, displayName);
```

# [Python](#tab/python)
```python
client = GameClient(server_url, student_code, display_name)
```

***

The examples obtain these values from environment variables or prompts via
the small settings helper. C# disposes the client when it is finished.

## Join and obtain an agent

# [C#](#tab/csharp)
```csharp
ClientRoomSession room = client.JoinRoom(roomCode);
AgentClient agent = room.GetAgent();
Console.WriteLine($"Room: {room.Name} ({room.JoinCode})");
Console.WriteLine($"Student / agent ID: {agent.Id}");
```

# [Python](#tab/python)
```python
room = client.join_room(room_code)
agent = room.get_agent()
print(f"Room code: {room.join_code}")
print(f"My student ID: {agent.id}")
```

***

`JoinRoom` / `join_room` authenticates if necessary and joins using the
**join code**, not the internal room ID. Rejoining with the same student
identity is safe. A room session represents one room; the agent facade sends
actions for that identity. Obtaining the facade does not start a match or
create a second player. You may join a running match when it has capacity
and a free spawn; team matches can require a team ID.

## Create a room from code

A player can also create a room and share its join code. This creates a room
with default settings and joins the creator as a player:

# [C#](#tab/csharp)
```csharp
ClientRoomSession room = client.CreateRoom("Practice arena");
Console.WriteLine(room.JoinCode);
```

# [Python](#tab/python)
```python
room = client.create_room("Practice arena")
print(room.join_code)
```

***

The host can configure a one-player solo room through the web interface, or
pass configuration when creating the room. The complete example below joins
an existing room; use the creation snippet instead if you are hosting.
See [lesson 2](02-start.md) for readiness and the countdown.

**Run:** Follow the [run instructions](index.md#run-a-lesson) for lesson 01.
The program prints the room code and your ID, then exits. If joining fails,
check the server address, access code, room code and room capacity.

## Complete example

# [C#](#tab/csharp)
[!code-csharp[](../../examples/csharp/tutorials/01-join/Program.cs)]

# [Python](#tab/python)
[!code-python[](../../examples/python/tutorials/lesson01.py)]

***
