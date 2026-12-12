using System.Text;

namespace IDM_UltraV3Pro.Processes;

internal sealed class BoundedTextBuffer
{
    private readonly int _maximumCharacters;
    private readonly StringBuilder _builder = new();
    private readonly object _syncRoot = new();

    public BoundedTextBuffer(int maximumCharacters)
    {
        _maximumCharacters = Math.Max(1024, maximumCharacters);
    }

    public bool WasTruncated { get; private set; }

    public void AppendLine(string line)
    {
        lock (_syncRoot)
        {
            _builder.AppendLine(line);
            if (_builder.Length <= _maximumCharacters)
            {
                return;
            }

            _builder.Remove(0, _builder.Length - _maximumCharacters);
            WasTruncated = true;
        }
    }

    public override string ToString()
    {
        lock (_syncRoot)
        {
            return _builder.ToString();
        }
    }
}
