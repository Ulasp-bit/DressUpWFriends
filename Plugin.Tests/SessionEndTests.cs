using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Tests;

public class SessionEndTests
{
    [Theory]
    // ajuste "volver a tu look" | no quiso guardar | se revierte
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]   // no guardar siempre revierte, aunque el ajuste diga mantener
    public void Not_saving_always_reverts_otherwise_the_setting_decides(bool revertSetting, bool declinedSave, bool reverts) =>
        Assert.Equal(reverts, SessionEnd.ShouldRevert(revertSetting, declinedSave));
}
