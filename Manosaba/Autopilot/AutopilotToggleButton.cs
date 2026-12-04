using Godot;

namespace Manosaba.Autopilot;

/// <summary>
/// 自動操作開關按鈕：膠囊形、左側循環箭頭圖示。
/// 關閉：深棕底、暗金框、圖示靜止；開啟：亮黃底、外發光脈動、圖示持續旋轉。文字沿用 settings_ui 的多語言設定。
/// </summary>
public sealed partial class AutopilotToggleButton : Button
{
    private const float IconSize = 22f;
    private const float IconLeft = 12f;

    private readonly StyleBoxFlat _off = MakeBox(new Color(0.24f, 0.15f, 0.08f, 0.92f), new Color(0.72f, 0.55f, 0.28f));
    private readonly StyleBoxFlat _offHover = MakeBox(new Color(0.33f, 0.21f, 0.11f, 0.95f), new Color(0.92f, 0.72f, 0.36f));
    private readonly StyleBoxFlat _on = MakeBox(new Color(1f, 0.78f, 0.22f), new Color(1f, 0.95f, 0.62f));
    private readonly StyleBoxFlat _onHover = MakeBox(new Color(1f, 0.85f, 0.35f), new Color(1f, 0.98f, 0.75f));
    private readonly SpinIcon _icon = new();
    private bool _active;
    private float _time;

    public AutopilotToggleButton()
    {
        FocusMode = FocusModeEnum.None;
        MouseFilter = MouseFilterEnum.Stop;
        CustomMinimumSize = new Vector2(0, 38);
        AddThemeFontSizeOverride("font_size", 18);
        AddThemeConstantOverride("outline_size", 6);
        AddThemeColorOverride("font_outline_color", new Color(0.18f, 0.09f, 0.02f));
        _icon.MouseFilter = MouseFilterEnum.Ignore;
        _icon.Size = new Vector2(IconSize, IconSize);
        _icon.PivotOffset = _icon.Size / 2;
        AddChild(_icon);
        ApplyState();
    }

    /// <summary>目前是否開啟（決定外觀與圖示旋轉）。</summary>
    public bool Active
    {
        get => _active;
        set { if (_active == value) return; _active = value; ApplyState(); }
    }

    private static StyleBoxFlat MakeBox(Color bg, Color border)
    {
        var b = new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            ContentMarginLeft = IconLeft + IconSize + 8,
            ContentMarginRight = 16,
            ContentMarginTop = 4,
            ContentMarginBottom = 4,
            AntiAliasing = true,
        };
        b.SetBorderWidthAll(2);
        b.SetCornerRadiusAll(19);
        return b;
    }

    private void ApplyState()
    {
        AddThemeStyleboxOverride("normal", _active ? _on : _off);
        AddThemeStyleboxOverride("hover", _active ? _onHover : _offHover);
        AddThemeStyleboxOverride("pressed", _active ? _onHover : _offHover);
        AddThemeStyleboxOverride("hover_pressed", _active ? _onHover : _offHover);
        var text = _active ? new Color(1f, 1f, 1f) : new Color(1f, 0.86f, 0.55f);
        foreach (var k in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color" })
            AddThemeColorOverride(k, text);
        _icon.Color = _active ? new Color(1f, 1f, 1f) : new Color(1f, 0.82f, 0.45f);
        _icon.Outline = _active ? new Color(0.55f, 0.3f, 0.02f) : new Color(0.12f, 0.06f, 0.02f);
        if (!_active)
        {
            _icon.Rotation = 0;
            _on.ShadowSize = 0;
            _onHover.ShadowSize = 0;
        }
        _icon.QueueRedraw();
    }

    public override void _Process(double delta)
    {
        _icon.Position = new Vector2(IconLeft, (Size.Y - IconSize) / 2);
        if (!_active) return;
        _time += (float)delta;
        _icon.Rotation += (float)delta * Mathf.Tau * 0.6f;   // 約 1.7 秒一圈
        // 外發光脈動
        float pulse = 0.5f + 0.5f * Mathf.Sin(_time * 4f);
        var glow = new Color(1f, 0.85f, 0.3f, 0.45f + 0.35f * pulse);
        foreach (var b in new[] { _on, _onHover })
        {
            b.ShadowColor = glow;
            b.ShadowSize = (int)(6 + 6 * pulse);
        }
    }

    /// <summary>兩段弧線＋箭頭的循環圖示。</summary>
    private sealed partial class SpinIcon : Control
    {
        public Color Color = Colors.White;
        public Color Outline = Colors.Black;

        public override void _Draw()
        {
            var c = Size / 2;
            float r = Size.X * 0.36f;
            DrawArrows(c, r, Outline, 5f, 1.25f);
            DrawArrows(c, r, Color, 2.6f, 1f);
        }

        private void DrawArrows(Vector2 c, float r, Color col, float width, float headScale)
        {
            for (int k = 0; k < 2; k++)
            {
                float start = k * Mathf.Pi + 0.35f;
                float end = start + Mathf.Pi - 0.75f;
                DrawArc(c, r, start, end, 16, col, width, true);
                // 箭頭：弧線終點、沿切線方向
                var tip = c + new Vector2(Mathf.Cos(end), Mathf.Sin(end)) * r;
                var tangent = new Vector2(-Mathf.Sin(end), Mathf.Cos(end));
                var normal = new Vector2(Mathf.Cos(end), Mathf.Sin(end));
                float h = 4.2f * headScale;
                var p1 = tip + tangent * h;
                var p2 = tip - tangent * h * 0.4f + normal * h;
                var p3 = tip - tangent * h * 0.4f - normal * h;
                DrawColoredPolygon(new[] { p1, p2, p3 }, col);
            }
        }
    }
}
