namespace DressUpWFriends.Plugin.Network;

// Qué pasa con tu look al terminar una sesión con tu pareja.
public static class SessionEnd
{
    // Si no quisiste guardar el look, siempre vuelves a como estabas. Si no, decide el ajuste
    // ("volver a tu look al terminar" o mantener el outfit).
    public static bool ShouldRevert(bool revertSetting, bool declinedSave) => declinedSave || revertSetting;
}
