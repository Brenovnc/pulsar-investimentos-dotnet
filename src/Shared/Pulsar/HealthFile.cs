namespace Shared.Pulsar;

/// <summary>Workers have no HTTP port; the Docker healthcheck tests for this file.</summary>
public static class HealthFile
{
    public static readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "healthy");

    public static void MarkHealthy() => File.WriteAllText(Path, "ok");

    public static void MarkUnhealthy() => File.Delete(Path);
}
