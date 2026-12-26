namespace GlamourLens.Core.Game;

/// <summary>Replay ordered inputs because native zoom and drag can clamp at each step.</summary>
public sealed class FramingHistory
{
    private nint camera;
    private readonly List<PreviewView> inputs = [];

    public bool HasInputs => inputs.Count > 0;
    public void Clear() => inputs.Clear();

    public void Record(nint current, PreviewView input)
    {
        if (current != camera || input.Reset) inputs.Clear();
        camera = current;
        if (input.Zoom != 0 || input.PanX != 0 || input.PanY != 0)
            inputs.Add(input with { Reset = false, Scale = null });
    }

    public PreviewView[] Save(nint current) => current == camera ? inputs.ToArray() : [];
}
