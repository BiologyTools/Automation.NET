# Automation.NET
Record and replay desktop mouse and keyboard input on Windows, Linux, and macOS.

## Usage example

With the .NET 10 SDK, open a terminal in the directory containing the `Automation.NET` checkout and create a console app that references it.

```sh
dotnet new console --name AutomationDemo --framework net10.0
cd AutomationDemo
dotnet add reference ../Automation.NET/Automation.NET.csproj
```

Replace `Program.cs` with the following code and run `dotnet run` from an interactive desktop session. Click into the app you want to automate, perform a few actions, and press **F12** to finish recording. Before replay, return the target app to its starting state. You have three seconds after pressing **Enter** to switch back to it. Press **F12** again to stop replay early.

```csharp
using Automation.NET;

var automation = new GuiAutomation();
const string recordingPath = "recording.json";

Console.WriteLine("Perform the actions you want to record, then press F12.");
GuiRecording recording = await automation.RecordAsync(promptUserIfDisabled: true);
recording.Save(recordingPath);

Console.WriteLine("Reset the target app, then press Enter to replay in three seconds.");
Console.ReadLine();

try
{
    await automation.ReplayAsync(GuiRecording.Load(recordingPath),
        preparationTime: TimeSpan.FromSeconds(3), promptUserIfDisabled: true);
}
catch (OperationCanceledException)
{
    Console.WriteLine("Replay stopped.");
}
```
