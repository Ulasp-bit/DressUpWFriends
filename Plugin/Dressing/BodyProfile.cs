using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Dressing;

// Perfiles de Customize+ en el formato de su API: {"Bones": {"nombre_hueso": {Translation, Rotation,
// Scaling, ChildScaling, ...}}}. Cada vector es {"X":..,"Y":..,"Z":..}.
// El hueso raíz ("n_root") escala al personaje entero, así que el "tamaño general" es multiplicar su
// Scaling. Se aplica encima del perfil elegido (o del que ya tenías) sin tocar los demás huesos.
// Ojo: mientras n_root esté cambiado, SimpleHeels no funciona en ese personaje.
public static class BodyProfile
{
    public const string RootBone = "n_root";
    public const float MinScale = 0.5f;
    public const float MaxScale = 1.5f;

    // Versión de plantilla que importa Customize+ (Templates → Import, desde el portapapeles).
    public const byte TemplateVersion = 7;

    // El cuerpo como texto para "Import" en Customize+: base64 de gzip(versión + JSON de plantilla), el
    // mismo formato que su botón de exportar. Solo pasa los campos de cada hueso que C+ toma de un perfil.
    public static string ToTemplateClipboard(string profileJson, string name)
    {
        var bones = new JObject();
        if (JObject.Parse(profileJson)["Bones"] is JObject source)
            foreach (var (bone, value) in source)
            {
                if (value is not JObject b) continue;
                var copy = new JObject();
                foreach (var field in new[] { "Translation", "Rotation", "Scaling", "PropagateTranslation", "PropagateRotation", "PropagateScale" })
                    if (b[field] is { } v) copy[field] = v.DeepClone();
                bones[bone] = copy;
            }
        var now = DateTimeOffset.UtcNow;
        var template = new JObject
        {
            ["Version"] = TemplateVersion,
            ["UniqueId"] = Guid.NewGuid(),
            ["CreationDate"] = now,
            ["ModifiedDate"] = now,
            ["Name"] = name,
            ["Bones"] = bones,
            ["IsWriteProtected"] = false,
            ["Source"] = 0,
        };
        var json = System.Text.Encoding.UTF8.GetBytes(template.ToString(Newtonsoft.Json.Formatting.None));
        using var output = new MemoryStream();
        using (var zip = new System.IO.Compression.GZipStream(output, System.IO.Compression.CompressionMode.Compress))
        {
            zip.WriteByte(TemplateVersion);
            zip.Write(json);
        }
        return Convert.ToBase64String(output.ToArray());
    }

    // Lo que el deslizador muestra como "100%" es exactamente el tamaño normal (si no, quedaría un perfil
    // temporal casi igual al tuyo en vez de quitarse).
    public static float ClampScale(float scale) =>
        float.IsNaN(scale) || Math.Abs(scale - 1f) < 0.005f ? 1f : Math.Clamp(scale, MinScale, MaxScale);

    // profileJson: El perfil base (de C+), o null para partir de cero. Si está roto, se ignora.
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

    // ¿El perfil cambia el tamaño del personaje entero? (raíz con escala distinta de 1, como lo mide C+).
    // C+ pone ese tamaño en el modelo y no lo devuelve al quitar el perfil: entonces hay que redibujar.
    public static bool ScalesWholeBody(string? profileJson)
    {
        if (Parse(profileJson)["Bones"]?[RootBone]?["Scaling"] is not JObject s) return false;
        return new[] { "X", "Y", "Z" }.Select(axis => Read(s, axis)).Any(v => v != 0 && v != 1);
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
