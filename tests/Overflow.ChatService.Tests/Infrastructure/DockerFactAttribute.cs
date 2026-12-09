using System.Diagnostics;

namespace Overflow.ChatService.Tests.Infrastructure;

/// <summary>A [Fact] that is skipped (and reported as skipped) when Docker is unavailable.</summary>
public sealed class DockerFactAttribute : FactAttribute
{
    public DockerFactAttribute()
    {
        if (!DockerAvailability.IsAvailable)
        {
            Skip = "Docker is not available: integration test skipped";
        }
    }
}

/// <summary>A [Theory] that is skipped (and reported as skipped) when Docker is unavailable.</summary>
public sealed class DockerTheoryAttribute : TheoryAttribute
{
    public DockerTheoryAttribute()
    {
        if (!DockerAvailability.IsAvailable)
        {
            Skip = "Docker is not available: integration test skipped";
        }
    }
}

public static class DockerAvailability
{
    public static readonly bool IsAvailable = Check();

    private static bool Check()
    {
        if (Environment.GetEnvironmentVariable("SKIP_DOCKER_TESTS") == "1")
        {
            return false;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo("docker", "info")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is null)
            {
                return false;
            }

            process.WaitForExit(10_000);
            return process.HasExited && process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
