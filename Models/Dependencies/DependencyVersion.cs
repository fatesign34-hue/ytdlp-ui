using System.Text.RegularExpressions;

namespace IDM_UltraV3Pro.Models.Dependencies;

public sealed class DependencyVersion : IComparable<DependencyVersion>, IEquatable<DependencyVersion>
{
    private readonly int[] _components;

    private DependencyVersion(string original, int[] components, string? suffix)
    {
        Original = original;
        _components = components;
        Suffix = suffix;
    }

    public string Original { get; }

    public string? Suffix { get; }

    public static DependencyVersion Parse(string value)
    {
        if (!TryParse(value, out DependencyVersion? version))
        {
            throw new FormatException($"'{value}' is not a supported dependency version.");
        }

        return version!;
    }

    public static bool TryParse(string? value, out DependencyVersion? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        Match match = Regex.Match(value.Trim(), @"^[vV]?(?<numbers>\d+(?:\.\d+)*)(?<suffix>[-+][0-9A-Za-z.-]+)?$");
        if (!match.Success)
        {
            return false;
        }

        string[] parts = match.Groups["numbers"].Value.Split('.');
        int[] components = new int[parts.Length];
        for (int index = 0; index < parts.Length; index++)
        {
            if (!int.TryParse(parts[index], out components[index]))
            {
                return false;
            }
        }

        string suffix = match.Groups["suffix"].Value;
        version = new DependencyVersion(value.Trim(), components, string.IsNullOrEmpty(suffix) ? null : suffix);
        return true;
    }

    public int CompareTo(DependencyVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        int count = Math.Max(_components.Length, other._components.Length);
        for (int index = 0; index < count; index++)
        {
            int left = index < _components.Length ? _components[index] : 0;
            int right = index < other._components.Length ? other._components[index] : 0;
            int comparison = left.CompareTo(right);
            if (comparison != 0)
            {
                return comparison;
            }
        }

        if (Suffix is null && other.Suffix is not null)
        {
            return 1;
        }

        if (Suffix is not null && other.Suffix is null)
        {
            return -1;
        }

        return string.Compare(Suffix, other.Suffix, StringComparison.OrdinalIgnoreCase);
    }

    public bool Equals(DependencyVersion? other) => CompareTo(other) == 0;

    public override bool Equals(object? obj) => obj is DependencyVersion other && Equals(other);

    public override int GetHashCode()
    {
        HashCode hash = new();
        int finalComponent = _components.Length - 1;
        while (finalComponent > 0 && _components[finalComponent] == 0)
        {
            finalComponent--;
        }

        for (int index = 0; index <= finalComponent; index++)
        {
            hash.Add(_components[index]);
        }

        hash.Add(Suffix, StringComparer.OrdinalIgnoreCase);
        return hash.ToHashCode();
    }

    public override string ToString() => Original;

    public static bool operator <(DependencyVersion left, DependencyVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(DependencyVersion left, DependencyVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(DependencyVersion left, DependencyVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(DependencyVersion left, DependencyVersion right) => left.CompareTo(right) >= 0;
}
