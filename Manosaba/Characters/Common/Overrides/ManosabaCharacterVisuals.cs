using Godot;
using Manosaba.Characters.Common.Powers;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Runs;

namespace Manosaba.Characters.Common.Overrides
{
	public partial class ManosabaCharacterVisuals : NCreatureVisuals
	{
		private NCreature? _creatureNode;
		private Creature? _creature;
		private CanvasItem? _majokaVisual;
		private readonly Dictionary<CanvasItem, bool> _baseVisualVisibility = new();

		/// <summary>True when the static Visuals sprite was replaced by a runtime-built Spine skeleton.</summary>
		protected bool UsesSpineBody { get; private set; }

		private Node2D? _spineBody;
		private GodotObject? _normalSpineData;
		private GodotObject? _majokaSpineData;
		private bool _spineShowsMajoka;

		public override void _Ready()
		{
			// Must run before base._Ready(), which binds %Visuals as the (Spine) body.
			UsesSpineBody = TryInstallSpineBody();
			base._Ready();

			_creatureNode = GetParent() as NCreature;
			_creature = _creatureNode?.Entity;
			if (_creature?.Player == null)
			{
				return;
			}

			_creature.CurrentHpChanged += OnHpChanged;
			_creature.Died += OnDied;
			_creature.Revived += OnRevived;

			InitializeMajokaVisuals();
			if (_majokaVisual != null || _majokaSpineData != null)
			{
				_creature.PowerApplied += OnPowerAppliedOrRemoved;
				_creature.PowerIncreased += OnPowerIncreased;
				_creature.PowerDecreased += OnPowerDecreased;
				_creature.PowerRemoved += OnPowerAppliedOrRemoved;
			}

			ApplyCombatVisibility();
			ApplyMajokaVisualState();
		}

		public override void _ExitTree()
		{
			if (_creature != null)
			{
				_creature.CurrentHpChanged -= OnHpChanged;
				_creature.Died -= OnDied;
				_creature.Revived -= OnRevived;
				_creature.PowerApplied -= OnPowerAppliedOrRemoved;
				_creature.PowerIncreased -= OnPowerIncreased;
				_creature.PowerDecreased -= OnPowerDecreased;
				_creature.PowerRemoved -= OnPowerAppliedOrRemoved;
			}

			base._ExitTree();
		}

		private void OnHpChanged(int _, int __) => ApplyCombatVisibility();
		private void OnDied(Creature _) => ApplyCombatVisibility();
		private void OnRevived(Creature _) => ApplyCombatVisibility();
		private void OnPowerAppliedOrRemoved(PowerModel _) => ApplyMajokaVisualState();
		private void OnPowerIncreased(PowerModel _, int __, bool ___) => ApplyMajokaVisualState();
		private void OnPowerDecreased(PowerModel _, bool __) => ApplyMajokaVisualState();

		private void ApplyCombatVisibility()
		{
			if (_creatureNode == null || _creature == null)
			{
				return;
			}

			_creatureNode.Visible = IsCreatureVisible(_creature);
		}

		/// <summary>
		/// Multiplayer normally hides dead Manosaba players; a Spine body instead stays on its last "die" frame.
		/// </summary>
		protected virtual bool IsCreatureVisible(Creature creature) =>
			RunManager.Instance.IsSingleplayerOrFakeMultiplayer || creature.IsAlive || UsesSpineBody;

		protected virtual bool UsesMajokaPortrait(Creature creature) =>
			creature.GetPowerAmount<MajokaPower>() >= 100;

		/// <summary>
		/// Spine resources are built at runtime because the mod's Godot editor has no Spine importer.
		/// Convention: res://Manosaba/animations/&lt;scene name&gt;/&lt;scene name&gt;.{json,atlas,png}.
		/// Falls back to the static sprite when the files are missing or fail to load.
		/// </summary>
		private bool TryInstallSpineBody()
		{
			string id = SceneFilePath.GetFile().GetBaseName();
			if (string.IsNullOrEmpty(id))
			{
				return false;
			}

			string dir = $"res://Manosaba/animations/{id}/";
			Node2D? staticVisuals = GetNodeOrNull<Node2D>("%Visuals");
			if (staticVisuals == null || !ClassDB.ClassExists("SpineSprite"))
			{
				return false;
			}

			GodotObject? data = LoadSpineData(dir, id);
			if (data == null || ClassDB.Instantiate("SpineSprite").AsGodotObject() is not Node2D spine)
			{
				return false;
			}

			_normalSpineData = data;
			_majokaSpineData = LoadSpineData(dir, id + "_majoka");
			_spineBody = spine;
			spine.Set("skeleton_data_res", data);
			spine.Position = SpineBodyOffset;
			spine.Scale = new Vector2(SpineBodyScale, SpineBodyScale);

			staticVisuals.UniqueNameInOwner = false;
			staticVisuals.Name = "StaticVisuals";
			staticVisuals.Visible = false;
			spine.Name = "Visuals";
			AddChild(spine);
			MoveChild(spine, staticVisuals.GetIndex());
			spine.Owner = this;
			spine.UniqueNameInOwner = true;
			EnsureFormVfxHolder(spine);
			GD.Print($"[Manosaba] Spine body installed for {id}.");
			return true;
		}

		/// <summary>Loads &lt;dir&gt;/&lt;name&gt;.atlas + .spine-json; null when missing or invalid.</summary>
		private static GodotObject? LoadSpineData(string dir, string name)
		{
			string atlasPath = dir + name + ".atlas";
			// spine-godot only parses ".spine-json" as JSON; anything else is read as binary .skel.
			string skeletonPath = dir + name + ".spine-json";
			if (!Godot.FileAccess.FileExists(atlasPath) || !Godot.FileAccess.FileExists(skeletonPath))
			{
				return null;
			}

			GodotObject atlas = ClassDB.Instantiate("SpineAtlasResource").AsGodotObject();
			GodotObject skeletonFile = ClassDB.Instantiate("SpineSkeletonFileResource").AsGodotObject();
			Error atlasError = (Error)atlas.Call("load_from_atlas_file", atlasPath).AsInt32();
			Error skeletonError = (Error)skeletonFile.Call("load_from_file", skeletonPath).AsInt32();
			if (atlasError != Error.Ok || skeletonError != Error.Ok)
			{
				GD.PushWarning($"[Manosaba] Spine files for {name} failed to load (atlas={atlasError}, skeleton={skeletonError}).");
				return null;
			}

			GodotObject data = ClassDB.Instantiate("SpineSkeletonDataResource").AsGodotObject();
			data.Set("atlas_res", atlas);
			data.Set("skeleton_file_res", skeletonFile);
			if (!data.Call("is_skeleton_data_loaded").AsBool())
			{
				GD.PushWarning($"[Manosaba] Spine skeleton data for {name} is invalid.");
				return null;
			}

			return data;
		}

		/// <summary>Swaps the Spine body between the normal and majoka skeletons and restarts the idle loop.</summary>
		private void ApplySpineMajokaState(bool isMajoka)
		{
			if (_spineBody == null || _majokaSpineData == null || isMajoka == _spineShowsMajoka
				|| !GodotObject.IsInstanceValid(_spineBody))
			{
				return;
			}

			_spineShowsMajoka = isMajoka;
			_spineBody.Set("skeleton_data_res", isMajoka ? _majokaSpineData : _normalSpineData);
			// The new skeleton starts on its default skin; let subclasses re-apply theirs.
			OnSpineSkeletonChanged(_spineBody);
			// A new skeleton starts with an empty animation state; send the animator back to idle.
			_creatureNode?.SetAnimationTrigger("Idle");
		}

		/// <summary>The runtime-built SpineSprite, or null when the static sprite is used.</summary>
		protected Node2D? SpineBodyNode => _spineBody != null && GodotObject.IsInstanceValid(_spineBody) ? _spineBody : null;

		/// <summary>Called after the Spine body switches skeleton data (normal / majoka).</summary>
		protected virtual void OnSpineSkeletonChanged(Node2D spineBody)
		{
		}

		/// <summary>
		/// With a Spine body the game calls RemoveFormVfx() on death (and AddFormVfx() for form powers), which throw
		/// without a %FormVfx holder and stall combat. Vanilla scenes place it just behind Visuals.
		/// </summary>
		private void EnsureFormVfxHolder(Node2D spineBody)
		{
			if (GetNodeOrNull("%FormVfx") != null)
			{
				return;
			}

			Control holder = new() { Name = "FormVfx", MouseFilter = Control.MouseFilterEnum.Ignore };
			AddChild(holder);
			MoveChild(holder, spineBody.GetIndex());
			holder.Owner = this;
			holder.UniqueNameInOwner = true;
		}

		/// <summary>Spine skeleton units are PSD pixels (~710 tall); scale to the static sprite's on-screen size.</summary>
		protected virtual float SpineBodyScale => 0.46f;

		protected virtual Vector2 SpineBodyOffset => new(6f, 10f);

		private void InitializeMajokaVisuals()
		{
			_majokaVisual = GetNodeOrNull<CanvasItem>("Visuals/Majoka");
			if (_majokaVisual == null)
			{
				return;
			}

			CanvasItem? visuals = GetNodeOrNull<CanvasItem>("Visuals");
			if (visuals == null)
			{
				return;
			}

			foreach (Node child in visuals.GetChildren())
			{
				if (child is CanvasItem childVisual)
				{
					_baseVisualVisibility[childVisual] = childVisual.Visible;
				}
			}
		}

		private void ApplyMajokaVisualState()
		{
			if (_creature != null && UsesSpineBody)
			{
				// Death strips the majoka power; keep the skeleton (and its "die" pose) the creature died in.
				if (_creature.IsAlive)
				{
					ApplySpineMajokaState(UsesMajokaPortrait(_creature));
				}

				return;
			}

			if (_creature == null || _majokaVisual == null)
			{
				return;
			}

			bool isMajoka = UsesMajokaPortrait(_creature);
			foreach ((CanvasItem visual, bool baseVisible) in _baseVisualVisibility)
			{
				if (!GodotObject.IsInstanceValid(visual))
				{
					continue;
				}

				visual.Visible = visual == _majokaVisual ? isMajoka : !isMajoka && baseVisible;
			}
		}
	}
}
