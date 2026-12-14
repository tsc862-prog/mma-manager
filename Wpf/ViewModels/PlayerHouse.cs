using MmaManager.Core.Model;

namespace MmaManager.Wpf.ViewModels;

/// <summary>
/// "Is this the player's house?" asked safely. A watcher's world has no player (<see cref="World.PlayerPromotion"/>
/// is id 0), and id 0 is also what a local club card carries (<c>LocalCircuit</c>: "nobody's show"), so a bare
/// <c>e.Promotion == w.PlayerPromotion</c> claims every hall show for a man who runs nothing. Every comparison
/// against the player's house in the app goes through here.
/// </summary>
internal static class PlayerHouse
{
    public static bool Is(World w, PromotionId id) => w.HasPlayer && id == w.PlayerPromotion;

    public static bool Is(World w, PromotionId? id) => id is { } p && Is(w, p);
}
