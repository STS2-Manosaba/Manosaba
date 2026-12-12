using Godot;
using Manosaba.Characters.Common.Overrides;
using Manosaba.Characters.Common.Powers;
using Manosaba.Characters.SawatariCoco.Equipment;
using manosaba.Characters.SawatariCoco.Helper;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace Manosaba.Characters.SawatariCoco.Visuals;

/// <summary>
/// Coco combat visuals.
/// Spine body (animations/sawatari_coco/): every equipment slot picks its own skin "&lt;series&gt;/&lt;piece&gt;"
/// ("plain/&lt;piece&gt;" when empty), combined at runtime, so any mix of pieces shows; normal and majoka
/// skeletons share the skin names.
/// Static fallback (sawatari_coco.tscn):
/// - Visuals/Sprite2D — default body (SawatariCoco.png in tscn)
/// - Visuals/Majoka — majoka body (SawatariCocoM.png in tscn)
/// Full set textures: res://Manosaba/images/characters/sawatari_coco/equipment/{series}.png
/// Majoka full set: .../equipment/{series}_majoka.png (e.g. punk_cat.png, punk_cat_majoka.png)
/// </summary>
public sealed partial class SawatariCocoCharacterVisuals : ManosabaCharacterVisuals
{
    private static readonly EquipmentSlot[] Slots =
        [EquipmentSlot.Headwear, EquipmentSlot.Top, EquipmentSlot.Skirt, EquipmentSlot.Shoes];

    private Creature? _creature;
    private Sprite2D? _normalSprite;
    private Sprite2D? _majokaSprite;
    private Texture2D? _defaultNormalTexture;
    private Texture2D? _defaultMajokaTexture;
    private EquipmentSeries? _lastFullSetSeries;
    private readonly EquipmentSeries[] _wornSeries = new EquipmentSeries[Slots.Length];
    private bool _skinApplied;

    public override void _Ready()
    {
        base._Ready();
        _creature = (GetParent() as MegaCrit.Sts2.Core.Nodes.Combat.NCreature)?.Entity;
        if (UsesSpineBody)
        {
            ReadWornSeries();
            ApplySpineSkin();
            return;
        }

        _normalSprite = GetNodeOrNull<Sprite2D>("Visuals/Sprite2D");
        _majokaSprite = GetNodeOrNull<Sprite2D>("Visuals/Majoka");
        _defaultNormalTexture = _normalSprite?.Texture;
        _defaultMajokaTexture = _majokaSprite?.Texture;
        _lastFullSetSeries = GetFullSetSeries();
        ApplyBodyTextures();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);

        if (_creature == null)
        {
            return;
        }

        if (UsesSpineBody)
        {
            // Death clears the equipment powers; re-skinning would reset the slots and hide the kneeling image.
            if (_creature.IsDead && _skinApplied)
            {
                return;
            }

            if (ReadWornSeries() || !_skinApplied)
            {
                ApplySpineSkin();
            }

            return;
        }

        EquipmentSeries? fullSetSeries = GetFullSetSeries();
        if (fullSetSeries == _lastFullSetSeries)
        {
            return;
        }

        _lastFullSetSeries = fullSetSeries;
        ApplyBodyTextures();
    }

    protected override void OnSpineSkeletonChanged(Node2D spineBody) => ApplySpineSkin();

    /// <summary>Refreshes the per-slot series; true when any slot changed.</summary>
    private bool ReadWornSeries()
    {
        bool changed = false;
        for (int i = 0; i < Slots.Length; i++)
        {
            EquipmentSeries series = _creature == null
                ? EquipmentSeries.None
                : SawatariCocoEquipmentHelper.GetSlotSeries(_creature, Slots[i]);
            if (series != _wornSeries[i])
            {
                _wornSeries[i] = series;
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>Builds one skin from the four worn pieces and puts it on the skeleton.</summary>
    private void ApplySpineSkin()
    {
        if (SpineBodyNode is not { } spine || spine.Call("get_skeleton").AsGodotObject() is not { } skeleton)
        {
            _skinApplied = false;
            return;
        }

        if (skeleton.Call("get_data").AsGodotObject() is not { } data)
        {
            _skinApplied = false;
            return;
        }

        GodotObject skin = spine.Call("new_skin", "coco-outfit").AsGodotObject();
        string[] pieceNames = new string[Slots.Length];
        for (int i = 0; i < Slots.Length; i++)
        {
            // Series not built into this skeleton yet fall back to the plain piece.
            string name = SawatariCocoEquipmentHelper.GetPieceSkinName(_wornSeries[i], Slots[i]);
            GodotObject? piece = FindSkin(data, name);
            if (piece == null)
            {
                name = SawatariCocoEquipmentHelper.GetPieceSkinName(EquipmentSeries.None, Slots[i]);
                piece = FindSkin(data, name);
            }

            pieceNames[i] = name;
            if (piece != null)
            {
                skin.Call("add_skin", piece);
            }
        }

        // Shoes refitted to the worn skirt (e.g. legs moved under knee-length trousers): "<series>/shoes@<skirt series>".
        int skirt = System.Array.IndexOf(Slots, EquipmentSlot.Skirt), shoes = System.Array.IndexOf(Slots, EquipmentSlot.Shoes);
        string skirtSeries = pieceNames[skirt][..pieceNames[skirt].IndexOf('/')];
        if (FindSkin(data, $"{pieceNames[shoes]}@{skirtSeries}") is { } fit)
        {
            skin.Call("add_skin", fit);
        }

        skeleton.Call("set_skin", skin);
        skeleton.Call("set_slots_to_setup_pose");
        _skinApplied = true;
    }

    private static GodotObject? FindSkin(GodotObject data, string name)
    {
        Variant found = data.Call("find_skin", name);
        return found.VariantType == Variant.Type.Object ? found.AsGodotObject() : null;
    }

    private EquipmentSeries? GetFullSetSeries()
        => _creature == null ? null : SawatariCocoEquipmentHelper.GetFullSetSeries(_creature);

    private void ApplyBodyTextures()
    {
        ApplySpriteTexture(_normalSprite, _defaultNormalTexture, isMajokaLayer: false);
        ApplySpriteTexture(_majokaSprite, _defaultMajokaTexture, isMajokaLayer: true);
    }

    private void ApplySpriteTexture(Sprite2D? sprite, Texture2D? defaultTexture, bool isMajokaLayer)
    {
        if (sprite == null)
        {
            return;
        }

        EquipmentSeries? fullSetSeries = _lastFullSetSeries;
        if (fullSetSeries is EquipmentSeries series)
        {
            string texturePath = SawatariCocoEquipmentHelper.GetFullSetVisualTexturePath(series, isMajokaLayer);
            if (!string.IsNullOrEmpty(texturePath)
                && ResourceLoader.Exists(texturePath)
                && ResourceLoader.Load<Texture2D>(texturePath) is { } outfitTexture)
            {
                sprite.Texture = outfitTexture;
                return;
            }
        }

        if (defaultTexture != null)
        {
            sprite.Texture = defaultTexture;
        }
    }
}
