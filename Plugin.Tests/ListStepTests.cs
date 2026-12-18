using DressUpWFriends.Plugin.Windows;

namespace DressUpWFriends.Plugin.Tests;

// Flechas en un combobox cerrado: el anterior o el siguiente de la lista, sin dar la vuelta.
public class ListStepTests
{
    private static readonly string[] List = ["a", "b", "c"];

    [Theory]
    [InlineData("b", 1, "c")]
    [InlineData("b", -1, "a")]
    [InlineData("c", 1, null)]    // ya es el último: no cambia
    [InlineData("a", -1, null)]   // ya es el primero: no cambia
    [InlineData("x", 1, "a")]     // no está en la lista: bajar empieza por el primero
    [InlineData("x", -1, "c")]    // y subir, por el último
    [InlineData(null, 1, "a")]
    [InlineData("b", 0, null)]
    public void Steps_to_the_neighbour(string? current, int direction, string? expected) =>
        Assert.Equal(expected, ListStep.Next(List, x => x == current, direction));

    [Fact]
    public void Empty_list_gives_nothing() =>
        Assert.Null(ListStep.Next(Array.Empty<string>(), _ => false, 1));
}
