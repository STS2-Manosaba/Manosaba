using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;

namespace Manosaba.AiTeammate;

/// <summary>
/// "Add AI teammate" under the invite button of the host's character select, built from the parts of that button. A click opens the
/// portraits of the Manosaba characters; a click on one adds the AI. With an AI in the lobby the button removes it.
/// The screen is cached and reused by every mode, so the button follows the state of the present lobby in _Process.
/// </summary>
internal sealed partial class NAiTeammateButton : Control
{
    internal const string NodeName = "ManosabaAiTeammate";
    private const int Columns = 7;
    private static readonly Vector2 ButtonSize = new(240f, 50f);
    private static readonly Vector2 PortraitSize = new(84f, 84f);
    private static readonly StringName S = new("s");
    private static readonly StringName V = new("v");
    private static readonly System.Reflection.FieldInfo? MaxPlayersField = AccessTools.Field(typeof(StartRunLobby), "_maxPlayers");

    private NCharacterSelectScreen? _screen;
    private Button? _button;
    private ShaderMaterial? _shader;
    private MegaRichTextLabel? _label;
    private PanelContainer? _picker;
    private string _add = "", _remove = "";

    /// <summary>Adds the button to the screen once; the screen keeps it.</summary>
    internal static void Attach(NCharacterSelectScreen screen)
    {
        var list = screen.GetNodeOrNull<Container>("RemotePlayerContainer/Container");
        var invite = list?.GetNodeOrNull<Control>("InviteButtonContainer/InviteButton");
        if (list == null || invite == null || list.HasNode(NodeName)) return;
        var node = new NAiTeammateButton { Name = NodeName, CustomMinimumSize = ButtonSize, MouseFilter = MouseFilterEnum.Ignore };
        node.Build(screen, invite);
        list.AddChild(node);
    }

    private void Build(NCharacterSelectScreen screen, Control invite)
    {
        _screen = screen;
        _add = AiLobby.Text("AI_TEAMMATE.add", "Add AI teammate");
        _remove = AiLobby.Text("AI_TEAMMATE.remove", "Remove AI teammate");
        _button = new Button { Flat = true, FocusMode = FocusModeEnum.None, CustomMinimumSize = ButtonSize, Size = ButtonSize };
        foreach (var style in new[] { "normal", "hover", "pressed", "disabled", "focus" })
            _button.AddThemeStyleboxOverride(style, new StyleBoxEmpty());
        if (invite.GetNodeOrNull<TextureRect>("Background")?.Duplicate() is TextureRect background)
        {
            _shader = (background.Material as ShaderMaterial)?.Duplicate() as ShaderMaterial;
            background.Material = _shader;
            _button.AddChild(background);
        }
        _label = invite.GetNodeOrNull<MegaRichTextLabel>("Label")?.Duplicate() as MegaRichTextLabel;
        if (_label != null) _button.AddChild(_label);
        else _button.Text = _add;
        _button.MouseEntered += () => Highlight(true);
        _button.MouseExited += () => Highlight(false);
        _button.Pressed += OnPressed;
        AddChild(_button);
        Visible = false;
    }

    private void Highlight(bool on)
    {
        float value = on && _button?.Disabled == false ? 1.1f : 1f;
        _shader?.SetShaderParameter(S, value);
        _shader?.SetShaderParameter(V, value);
    }

    public override void _Process(double delta)
    {
        // the host can change the party until they are ready themselves
        var lobby = _screen?.Lobby;
        bool show = lobby != null && lobby.NetService.Type == NetGameType.Host && !lobby.LocalPlayer.isReady;
        if (Visible != show) Visible = show;
        if (!show || lobby == null)
        {
            ClosePicker();
            return;
        }
        bool hasAi = lobby.Players.Any(p => AiPeer.IsAi(p.id));
        bool full = !hasAi && MaxPlayersField?.GetValue(lobby) is int max && lobby.Players.Count >= max;
        string text = hasAi ? _remove : _add;
        if (_label != null) _label.SetTextAutoSize(text);
        else if (_button != null) _button.Text = text;
        if (_button != null) _button.Disabled = full;
        Modulate = full ? new Color(1f, 1f, 1f, 0.5f) : Colors.White;
        if (hasAi || full) ClosePicker();
        if (GetParent() is { } list && GetIndex() != list.GetChildCount() - 1) list.MoveChild(this, -1);   // new players are added at the end
    }

    private void OnPressed()
    {
        if (_screen?.Lobby is not { } lobby) return;
        if (AiLobby.RemoveLast(lobby)) return;
        if (_picker != null) ClosePicker();
        else OpenPicker();
    }

    private void ClosePicker()
    {
        if (_picker == null) return;
        _picker.QueueFree();
        _picker = null;
    }

    private void OpenPicker()
    {
        if (_screen == null || _button == null) return;
        _picker = BuildPicker(AiLobby.Characters(), _label, character =>
        {
            if (_screen?.Lobby is { } lobby) AiLobby.Add(lobby, character);
            ClosePicker();
        });
        _screen.AddChild(_picker);   // above the other parts of the screen
        _picker.GlobalPosition = new Vector2(_button.GlobalPosition.X + ButtonSize.X + 16f, 45f);
    }

    private static PanelContainer BuildPicker(List<CharacterModel> characters, MegaRichTextLabel? labelTemplate, Action<CharacterModel> choose)
    {
        var dim = new Color(0.75f, 0.75f, 0.75f);
        var panel = new PanelContainer { Name = NodeName + "Picker", MouseFilter = MouseFilterEnum.Stop };
        var style = new StyleBoxFlat { BgColor = new Color(0.07f, 0.11f, 0.14f, 0.96f), BorderColor = new Color(0.55f, 0.72f, 0.74f, 0.9f) };
        style.SetBorderWidthAll(2);
        style.SetCornerRadiusAll(10);
        style.SetContentMarginAll(14);
        panel.AddThemeStyleboxOverride("panel", style);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        var grid = new GridContainer { Columns = Columns };
        grid.AddThemeConstantOverride("h_separation", 8);
        grid.AddThemeConstantOverride("v_separation", 8);
        var name = labelTemplate?.Duplicate() as MegaRichTextLabel;
        foreach (var character in characters)
        {
            string title = character.Title.GetFormattedText();
            var portrait = new TextureButton
            {
                TextureNormal = character.CharacterSelectIcon,
                IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = PortraitSize,
                FocusMode = FocusModeEnum.None,
                SelfModulate = dim,
            };
            portrait.MouseEntered += () =>
            {
                portrait.SelfModulate = Colors.White;
                name?.SetTextAutoSize(title);
            };
            portrait.MouseExited += () => portrait.SelfModulate = dim;
            portrait.Pressed += () => choose(character);
            grid.AddChild(portrait);
        }
        if (name != null)
        {
            name.CustomMinimumSize = new Vector2(0f, 34f);
            name.SetTextAutoSize(AiLobby.Text("AI_TEAMMATE.pick", "Choose the AI's character"));
            column.AddChild(name);
        }
        column.AddChild(grid);
        panel.AddChild(column);
        return panel;
    }
}
