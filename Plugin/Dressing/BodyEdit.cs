using System.Numerics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Dressing;

// Lo que se edita de un hueso (los modos del editor de Customize+).
public enum BoneAttribute { Position, Rotation, Scale }

// Posición, rotación (grados) y escala de un hueso, como en el editor de Customize+.
public readonly record struct BoneTransform(Vector3 Translation, Vector3 Rotation, Vector3 Scaling)
{
    public static readonly BoneTransform Identity = new(Vector3.Zero, Vector3.Zero, Vector3.One);

    // Este hueso con una sola parte (posición, rotación o escala) tomada de otro.
    public BoneTransform WithAttribute(BoneAttribute attribute, BoneTransform from) => attribute switch
    {
        BoneAttribute.Position => this with { Translation = from.Translation },
        BoneAttribute.Rotation => this with { Rotation = from.Rotation },
        _ => this with { Scaling = from.Scaling },
    };

    // El mismo cambio para el hueso del otro lado (igual que la "reflexión estándar" de C+).
    public BoneTransform Reflected() => new(
        Translation with { Z = -Translation.Z },
        new Vector3(-Rotation.X, -Rotation.Y, Rotation.Z),
        Scaling);
}

// Un cuerpo en edición: parte de un perfil de C+ (el "base") y se le cambian huesos. Guarda el JSON
// de cada hueso entero, así los campos que no editamos (ChildScaling, etc.) se conservan.
public sealed class BodyEdit
{
    private readonly Dictionary<string, JObject> original;
    private readonly Dictionary<string, JObject> bones;

    private BodyEdit(Dictionary<string, JObject> original)
    {
        this.original = original;
        bones = original.ToDictionary(p => p.Key, p => (JObject)p.Value.DeepClone());
    }

    public static BodyEdit FromProfile(string? profileJson)
    {
        var parsed = new Dictionary<string, JObject>();
        if (!string.IsNullOrWhiteSpace(profileJson))
        {
            try
            {
                if (JToken.Parse(profileJson) is JObject { } profile && profile["Bones"] is JObject list)
                    foreach (var (name, value) in list)
                        if (value is JObject bone) parsed[name] = bone;
            }
            catch (JsonException) { /* perfil roto: se parte de cero */ }
        }
        return new BodyEdit(parsed);
    }

    public BoneTransform Get(string bone) => Read(bones.GetValueOrDefault(bone));

    // El hueso como estaba antes de cualquier cambio (en el perfil base).
    public BoneTransform Original(string bone) => Read(original.GetValueOrDefault(bone));

    // ¿El cambio de esa parte se aplica también a los huesos hijos? (el botón de cadena de C+)
    public bool Propagates(string bone, BoneAttribute attribute) => ReadPropagate(bones.GetValueOrDefault(bone), attribute);

    public void SetPropagate(string bone, BoneAttribute attribute, bool on, bool mirror)
    {
        WritePropagate(bone, attribute, on);
        if (mirror && BoneCatalog.Get(bone).Mirror is { } other) WritePropagate(other, attribute, on);
    }

    private void WritePropagate(string bone, BoneAttribute attribute, bool on)
    {
        if (!bones.TryGetValue(bone, out var json))
        {
            if (!on) return;
            Write(bone, Get(bone));
            json = bones[bone];
        }
        json[PropagateField(attribute)] = on;
    }

    private static string PropagateField(BoneAttribute attribute) => attribute switch
    {
        BoneAttribute.Position => "PropagateTranslation",
        BoneAttribute.Rotation => "PropagateRotation",
        _ => "PropagateScale",
    };

    private static bool ReadPropagate(JObject? bone, BoneAttribute attribute) =>
        bone?[PropagateField(attribute)] is { Type: JTokenType.Boolean } value && value.Value<bool>();

    public void Set(string bone, BoneTransform value, bool mirror)
    {
        Write(bone, value);
        if (mirror && BoneCatalog.Get(bone).Mirror is { } other) Write(other, value.Reflected());
    }

    // Devuelve el hueso (y su espejo) al valor del perfil base; si no estaba en él, lo quita.
    public void Reset(string bone, bool mirror)
    {
        ResetOne(bone);
        if (mirror && BoneCatalog.Get(bone).Mirror is { } other) ResetOne(other);
    }

    public bool IsChanged(string bone) =>
        Get(bone) != Original(bone)
        || Enum.GetValues<BoneAttribute>().Any(a => Propagates(bone, a) != ReadPropagate(original.GetValueOrDefault(bone), a));

    public IEnumerable<string> ChangedBones => bones.Keys.Union(original.Keys).Where(IsChanged);

    public bool HasChanges => ChangedBones.Any();

    public string ToJson()
    {
        var list = new JObject();
        foreach (var (name, bone) in bones) list[name] = bone.DeepClone();
        return new JObject { ["Bones"] = list }.ToString(Formatting.None);
    }

    private void ResetOne(string bone)
    {
        if (original.TryGetValue(bone, out var value)) bones[bone] = (JObject)value.DeepClone();
        else bones.Remove(bone);
    }

    private void Write(string bone, BoneTransform value)
    {
        if (!bones.TryGetValue(bone, out var json))
        {
            json = new JObject { ["ChildScaling"] = Vector(Vector3.One) };
            bones[bone] = json;
        }
        json["Translation"] = Vector(value.Translation);
        json["Rotation"] = Vector(value.Rotation);
        json["Scaling"] = Vector(value.Scaling);
    }

    private static BoneTransform Read(JObject? bone) => bone is null
        ? BoneTransform.Identity
        : new BoneTransform(
            ReadVector(bone["Translation"], 0f),
            ReadVector(bone["Rotation"], 0f),
            ReadVector(bone["Scaling"], 1f));

    private static Vector3 ReadVector(JToken? v, float fallback) => v is JObject o
        ? new Vector3(ReadFloat(o["X"], fallback), ReadFloat(o["Y"], fallback), ReadFloat(o["Z"], fallback))
        : new Vector3(fallback);

    private static float ReadFloat(JToken? t, float fallback) =>
        t?.Type is JTokenType.Float or JTokenType.Integer ? t.Value<float>() : fallback;

    private static JObject Vector(Vector3 v) => new() { ["X"] = v.X, ["Y"] = v.Y, ["Z"] = v.Z };
}
