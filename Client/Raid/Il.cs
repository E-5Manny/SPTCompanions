using System.Collections.Generic;
using System.Linq;
using EFT.InventoryLogic;
using Il2CppInterop.Runtime.InteropTypes;
using SPTushonka.Reflection.Il2Cpp;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// What C# can't tell of the game's own objects on 5.0: <c>is</c> and <c>as</c> only see the type an object was handed
/// over as, and <c>==</c> compares the wrappers unless the type is one of Unity's.
/// </summary>
internal static class Il
{
    internal static bool Is<T>(this IIl2CppObjectBase one) where T : class, IIl2CppObjectBase => one != null && one.TryCast<T>() != null;

    internal static T As<T>(this IIl2CppObjectBase one) where T : class, IIl2CppObjectBase => one?.TryCast<T>();

    internal static bool Same(this IIl2CppObjectBase one, IIl2CppObjectBase other) => one != null && other != null && one.Pointer == other.Pointer;

    /// <summary>An item and everything in and on it, as a list of ours (none for null).</summary>
    internal static List<Item> Under(Item top) => top == null ? new List<Item>() : top.GetAllItems().ToManagedList().ToList();
}
