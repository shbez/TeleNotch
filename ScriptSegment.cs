using CommunityToolkit.Mvvm.ComponentModel;

namespace NativeTele;

public partial class ScriptSegment : ObservableObject
{
    [ObservableProperty]
    private string _text = string.Empty;

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private bool _isCompleted;

    public ScriptSegment(string text)
    {
        _text = text;
    }
}
