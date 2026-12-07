using Dalamud.Game.Command;
using Dalamud.Plugin;

namespace AlwaysBeCasting;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/abc";

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        pluginInterface.Create<Service>();

        Service.CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Always Be Casting (in development).",
        });
    }

    public void Dispose()
    {
        Service.CommandManager.RemoveHandler(Command);
    }

    private void OnCommand(string command, string arguments)
    {
        Service.ChatGui.Print("Always Be Casting is still being built.");
    }
}
