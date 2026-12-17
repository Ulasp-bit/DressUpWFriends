using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;

namespace DressUpWFriends.Plugin.Interop;

/// <summary>
/// Lee (solo lee) los nombres de los huesos del esqueleto del personaje, como hace Customize+: así el
/// editor muestra solo los huesos que existen (cola, orejas de viera, huesos de ropa, etc.).
/// Hay que llamarlo desde el hilo de dibujo.
/// </summary>
public static unsafe class GameSkeleton
{
    /// <summary>Los nombres de los huesos (sin repetir), o null si el personaje no está cargado.</summary>
    public static IReadOnlyList<string>? BoneNames(nint characterAddress)
    {
        if (characterAddress == 0) return null;
        var drawObject = ((GameObject*)characterAddress)->DrawObject;
        if (drawObject == null
            || ((SceneObject*)drawObject)->GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase)
            return null;

        var skeleton = ((CharacterBase*)drawObject)->Skeleton;
        if (skeleton == null || skeleton->PartialSkeletons == null) return null;

        var names = new List<string>();
        var seen = new HashSet<string>();
        for (var p = 0; p < skeleton->PartialSkeletonCount; p++)
        {
            var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if (pose == null || pose->Skeleton == null) continue;
            var bones = pose->Skeleton->Bones;
            for (var b = 0; b < bones.Length; b++)
            {
                var name = bones[b].Name.String;
                if (!string.IsNullOrEmpty(name) && seen.Add(name)) names.Add(name);
            }
        }
        return names.Count > 0 ? names : null;
    }
}
