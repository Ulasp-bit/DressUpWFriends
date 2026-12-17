using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Dressing;

/// <summary>
/// Perfiles de Customize+ en el formato de su API: {"Bones": {"nombre_hueso": {Translation, Rotation,
/// Scaling, ChildScaling, ...}}}. Cada vector es {"X":..,"Y":..,"Z":..}.
///
/// El hueso raíz ("n_root") escala al personaje entero, así que el "tamaño general" es multiplicar su
/// Scaling. Se aplica encima del perfil elegido (o del que ya tenías) sin tocar los demás huesos.
/// Ojo: mientras n_root esté cambiado, SimpleHeels no funciona en ese personaje.
/// </summary>
public static class BodyProfile
{
    public const string RootBone = "n_root";
    public const float MinScale = 0.5f;
    public const float MaxScale = 1.5f;

    public static float ClampScale(float scale) => float.IsNaN(scale) ? 1f : Math.Clamp(scale, MinScale, MaxScale);

    /// <param name="profileJson">El perfil base (de C+), o null para partir de cero. Si está roto, se ignora.</param>
    public static string WithOverallScale(string? profileJson, float scale)
    {
        scale = ClampScale(scale);
        var profile = Parse(profileJson);
        var bones = (JObject)profile["Bones"]!;

        if (bones[RootBone] is not JObject root)
        {
            // Sin cambio de tamaño no hace falta la raíz. Y conviene no ponerla: si C+ toca n_root,
            // SimpleHeels deja de funcionar en ese personaje (lo dice en su propia ventana).
            if (Math.Abs(scale - 1f) < 0.0005f) return profile.ToString(Formatting.None);
            root = NeutralBone();
            bones[RootBone] = root;
        }

        var current = root["Scaling"] is JObject s ? s : Vector(1, 1, 1);
        root["Scaling"] = Vector(Read(current, "X") * scale, Read(current, "Y") * scale, Read(current, "Z") * scale);
        return profile.ToString(Formatting.None);
    }

    private static JObject Parse(string? json)
    {
        JObject? profile = null;
        if (!string.IsNullOrWhiteSpace(json))
        {
            try { profile = JToken.Parse(json) as JObject; }
            catch (JsonException) { profile = null; }
        }
        if (profile?["Bones"] is not JObject) profile = new JObject { ["Bones"] = new JObject() };
        return profile;
    }

    private static JObject NeutralBone() => new()
    {
        ["Translation"] = Vector(0, 0, 0),
        ["Rotation"] = Vector(0, 0, 0),
        ["Scaling"] = Vector(1, 1, 1),
        ["ChildScaling"] = Vector(1, 1, 1),
    };

    private static JObject Vector(float x, float y, float z) => new() { ["X"] = x, ["Y"] = y, ["Z"] = z };

    private static float Read(JObject v, string axis) =>
        v[axis]?.Type is JTokenType.Float or JTokenType.Integer ? v[axis]!.Value<float>() : 1f;
}
