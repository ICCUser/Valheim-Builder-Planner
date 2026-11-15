using System.Linq;
using Godot;

namespace ValheimPlanner;

// Piece mods in the interface. Everything here stays invisible while no mod is installed.
public partial class Main
{
    /// <summary>A mod finished reading in the background: its pieces are now in the catalog.</summary>
    void OnModsChanged()
    {
        if (!_started || _list == null) return;
        RefreshList();
        UpdateTally();
    }
}
