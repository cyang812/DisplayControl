using System.Windows.Input;
using DisplayControl.Services;

namespace DisplayControl.Tests;

public class HotkeyParserTests
{
    [Theory]
    [InlineData(Key.Back)]
    [InlineData(Key.Delete)]
    public void FromWpfKey_BackOrDeleteWithoutModifiers_ClearsBinding(Key key)
    {
        var cleared = HotkeyParser.FromWpfKey(ModifierKeys.None, key);
        Assert.True(cleared.IsEmpty);
        Assert.Equal("未绑定", cleared.DisplayText);
    }

    [Fact]
    public void FromWpfKey_CtrlAltE_ProducesWin32ModifiersAndDisplayText()
    {
        var binding = HotkeyParser.FromWpfKey(ModifierKeys.Control | ModifierKeys.Alt, Key.E);
        Assert.False(binding.IsEmpty);
        Assert.Equal(0x0002u | 0x0001u, binding.Modifiers);
        Assert.Equal(0x45u, binding.VirtualKey);
        Assert.Equal("Ctrl+Alt+E", binding.DisplayText);
    }

    [Fact]
    public void FromWpfKey_BareLetterWithoutModifiers_ReturnsEmptyToAvoidHijackingNormalTyping()
    {
        var binding = HotkeyParser.FromWpfKey(ModifierKeys.None, Key.A);
        Assert.True(binding.IsEmpty);
    }
}
