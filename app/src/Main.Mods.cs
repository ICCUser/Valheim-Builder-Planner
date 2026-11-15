using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;

namespace ValheimPlanner;

// Piece mods in the interface. Everything here stays invisible while no mod is installed.
public partial class Main
{
    OptionButton _modFilter = null!;
    Button _modsBtn = null!;
    AcceptDialog _modsDlg = null!;
    VBoxContainer _modsRows = null!;
    /// <summary>Piece list filter: null = everything, "" = the game's own pieces, else a mod name.</summary>
    string? _modFilterName;

    bool HasMods => _mods != null && _mods.Entries.Count > 0;

    /// <summary>A mod finished reading in the background: its pieces are now in the catalog.</summary>
    void OnModsChanged()
    {
        if (!_started || _list == null) return;
        UpgradeMissingPieces();
        RefreshModUi();
        RefreshList();
        UpdateTally();
    }

    Button BuildModsButton(Control layer)
    {
        _modsBtn = UiTheme.Btn("Mods");
        _modsBtn.Visible = false;
        _modsDlg = new AcceptDialog { Title = "Mods", OkButtonText = "Close", MinSize = new Vector2I(620, 0) };
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        var intro = new Label
        {
            Text = "Building pieces of the mods installed on this computer are found automatically. Untick a mod to hide its pieces.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(580, 0),
        };
        intro.AddThemeColorOverride("font_color", UiTheme.TextDim);
        box.AddChild(intro);
        _modsRows = new VBoxContainer();
        _modsRows.AddThemeConstantOverride("separation", 8);
        box.AddChild(_modsRows);
        var note = new Label
        {
            Text = "Costs of modded pieces are not known: mods set them in their own code. A plan that uses modded pieces needs these mods in the game, and Valheim turns achievements off while mods are loaded.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(580, 0),
        };
        note.AddThemeFontSizeOverride("font_size", 12);
        note.AddThemeColorOverride("font_color", UiTheme.TextDim);
        box.AddChild(note);
        _modsDlg.AddChild(box);
        _modsDlg.Confirmed += () => { if (!_planMode) SetFreeCursor(false); };
        _modsDlg.Canceled += () => { if (!_planMode) SetFreeCursor(false); };
        layer.AddChild(_modsDlg);
        _modsBtn.Pressed += OpenMods;
        return _modsBtn;
    }

    void OpenMods()
    {
        SetFreeCursor(true);
        FillModRows();
        _modsDlg.PopupCentered();
    }

    OptionButton BuildModFilter()
    {
        _modFilter = new OptionButton { Visible = false, FocusMode = Control.FocusModeEnum.None, AutoTranslateMode = AutoTranslateModeEnum.Disabled, FitToLongestItem = false, ClipText = true, TooltipText = Loc.T("Show the game's pieces, a mod's pieces, or everything") };
        _modFilter.ItemSelected += i =>
        {
            _modFilterName = i == 0 ? null : i == 1 ? "" : _modFilter.GetItemText((int)i);
            RefreshList();
        };
        return _modFilter;
    }

    /// <summary>Shows or hides the mod controls and refreshes their content (after a mod loads, or a language change).</summary>
    void RefreshModUi()
    {
        if (_modFilter == null) return;
        bool has = HasMods;
        _modsBtn.Visible = has;
        var names = has ? _mods!.Entries.Where(e => e.Problem == null && !e.Hidden).Select(e => e.Name).Distinct().ToList() : new List<string>();
        _modFilter.Visible = names.Count > 0;
        if (_modFilterName is { Length: > 0 } cur && !names.Contains(cur)) _modFilterName = null;
        _modFilter.Clear();
        _modFilter.AddItem(Loc.T("All pieces"));
        _modFilter.AddItem(Loc.T("Vanilla only"));
        foreach (var n in names) _modFilter.AddItem(n);
        _modFilter.Select(_modFilterName == null ? 0 : _modFilterName == "" ? 1 : 2 + names.IndexOf(_modFilterName));
        if (_modsDlg.Visible) FillModRows();
    }

    void FillModRows()
    {
        foreach (var c in _modsRows.GetChildren()) { _modsRows.RemoveChild(c); c.QueueFree(); }
        foreach (var e in _mods!.Entries)
        {
            var entry = e;
            var row = new VBoxContainer();
            row.AddThemeConstantOverride("separation", 0);
            var check = new CheckBox
            {
                Text = $"{e.Name}  —  {Loc.N("{0} piece", "{0} pieces", e.Pieces)}", ButtonPressed = !e.Hidden, Disabled = e.Problem != null,
                AutoTranslateMode = AutoTranslateModeEnum.Disabled, FocusMode = Control.FocusModeEnum.None,
            };
            check.Toggled += on => { _mods.SetHidden(entry, !on); RefreshModUi(); RefreshList(); };
            row.AddChild(check);
            string detail = Loc.F("Found in: {0}", string.Join(", ", e.Sources));
            if (e.Skipped > 0) detail += " · " + Loc.N("{0} piece could not be read", "{0} pieces could not be read", e.Skipped);
            var lbl = new Label { Text = "      " + detail, AutoTranslateMode = AutoTranslateModeEnum.Disabled, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(580, 0) };
            lbl.AddThemeFontSizeOverride("font_size", 12);
            lbl.AddThemeColorOverride("font_color", UiTheme.TextDim);
            row.AddChild(lbl);
            if (e.Problem != null)
            {
                var pb = new Label { Text = "      ⚠ " + Loc.F("Could not be read: {0}", e.Problem), AutoTranslateMode = AutoTranslateModeEnum.Disabled, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(580, 0) };
                pb.AddThemeFontSizeOverride("font_size", 12);
                pb.AddThemeColorOverride("font_color", new Color(0.95f, 0.45f, 0.35f));
                row.AddChild(pb);
            }
            _modsRows.AddChild(row);
        }
        if (_mods.Busy && _mods.CurrentName is { } reading)
            _modsRows.AddChild(new Label { Text = Loc.F("Reading mod: {0}…", reading), AutoTranslateMode = AutoTranslateModeEnum.Disabled });
        _modsDlg.ResetSize();
    }

    /// <summary>Whether a catalog piece shows in the piece list with the current mod settings.</summary>
    bool ModVisible(PieceDef p)
    {
        if (p.Missing) return false;
        if (p.Mod == null) return _modFilterName is null or "";
        if (_mods != null && _mods.IsHidden(p)) return false;
        return _modFilterName == null || _modFilterName == p.Mod;
    }

    static string ListLabel(PieceDef p) => p.Mod != null ? "◆ " + p.Label : p.Label;

    /// <summary>Text of the "Selected piece" box for a modded or missing piece.</summary>
    string ModInfoText(PieceDef def)
    {
        if (def.Missing)
            return $"{def.Prefab}\n" + Loc.T("This piece comes from a mod that is not installed here. It is kept in the plan and shown as a grey box.");
        var sb = new StringBuilder();
        sb.Append($"{def.Label}  {def.SizeText}\n");
        sb.Append(Loc.F("From mod: {0}", def.Mod!) + "\n");
        sb.Append((def.CostUnknown ? Loc.T("Cost: unknown (modded piece)") : Loc.F("Cost: {0}", CostText(def))) + "\n");
        sb.Append(Loc.F("Material: {0}", MaterialName(def.Material)) + "\n");
        sb.Append(Loc.F("Snap points: {0}", def.Snaps.Count));
        return sb.ToString();
    }

    /// <summary>First lines of the plan summary when the plan needs mods; empty for a vanilla plan.</summary>
    string ModNotice()
    {
        var mods = _placed.Where(p => p.Def.Mod != null).Select(p => p.Def.Mod!).Distinct().OrderBy(n => n).ToList();
        int missing = _placed.Count(p => p.Def.Missing);
        if (mods.Count == 0 && missing == 0) return "";
        var sb = new StringBuilder();
        string gold = UiTheme.Gold.ToHtml(false);
        if (mods.Count > 0)
            sb.AppendLine($"[color=#{gold}]◆ " + Loc.F("This plan uses mods: {0}. It needs them in the game, and Valheim turns achievements off while mods are loaded.", string.Join(", ", mods)) + "[/color]");
        if (missing > 0)
            sb.AppendLine($"[color=#{gold}]◆ " + Loc.N("{0} piece from a mod that is not installed", "{0} pieces from a mod that is not installed", missing) + "[/color]");
        sb.AppendLine();
        return sb.ToString();
    }

    /// <summary>"3 × name" lines for the pieces whose cost the planner cannot know (modded or missing); empty when there are none.</summary>
    public static List<string> UnknownCostLines(IEnumerable<PieceDef> defs) =>
        defs.Where(d => d.CostUnknown || d.Missing).GroupBy(d => d).OrderByDescending(g => g.Count())
            .Select(g => $"{g.Count(),5} × {(g.Key.Missing ? g.Key.Prefab : g.Key.Label)}").ToList();

    static void AppendUnknownCosts(StringBuilder sb, IEnumerable<PieceDef> defs)
    {
        var lines = UnknownCostLines(defs);
        if (lines.Count == 0) return;
        sb.AppendLine(Loc.T("Modded pieces (cost not known):"));
        foreach (var l in lines) sb.AppendLine("  " + l);
    }

    /// <summary>Pieces loaded as grey boxes whose mod has now been read become the real pieces.</summary>
    void UpgradeMissingPieces()
    {
        bool any = false;
        foreach (var p in _placed)
        {
            if (!p.Def.Missing || !_cat.ByPrefab.TryGetValue(p.Def.Prefab, out var real)) continue;
            // Same Placed object (the undo history and the selection point at it), new shape.
            _byBody.Remove(p.Body.GetInstanceId());
            p.Body.QueueFree();
            var basis = new Basis(Vector3.Up, Mathf.DegToRad(p.Rot * RotStepDeg));
            var body = PieceVisuals.BuildSolid(real);
            body.Transform = new Transform3D(basis, p.Pos);
            _world.AddChild(body);
            p.Def = real; p.Body = body; p.Node = StabilityNode.Create(real, p.Pos, basis);
            p.Level = LevelOf(p.Node);
            p.Meshes.Clear(); p.Meshes.AddRange(body.GetChildren().OfType<MeshInstance3D>());
            _byBody[body.GetInstanceId()] = p;
            any = true;
        }
        if (any) Restabilize();
    }

    static StandardMaterial3D? _missingMat;
    /// <summary>Look of a piece whose mod is not installed: a translucent grey box.</summary>
    static StandardMaterial3D MissingMat => _missingMat ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.62f, 0.62f, 0.66f, 0.55f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        Roughness = 1f, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };
}
