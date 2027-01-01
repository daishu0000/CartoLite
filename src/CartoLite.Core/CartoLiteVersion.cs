using System.Reflection;

namespace CartoLite.Core;

public static class CartoLiteVersion
{
    public static string Value { get; } = typeof(CartoLiteVersion).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
}
