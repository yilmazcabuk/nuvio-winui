namespace Nuvio.Domain.Streams;

/// <summary>A display-only option. Labels never contain configured paths or query strings.</summary>
public sealed class ProviderChoice(string label)
{
    public string Label { get; } = label;
    public override string ToString() => Label;
}
