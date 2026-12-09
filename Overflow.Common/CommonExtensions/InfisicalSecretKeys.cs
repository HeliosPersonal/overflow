using Microsoft.Extensions.Configuration;

namespace Overflow.Common.CommonExtensions;

public static class InfisicalSecretKeys
{
    /// <summary>
    /// Converts an Infisical SCREAMING_SNAKE_CASE secret key to a .NET <see cref="IConfiguration"/> key.
    /// <list type="bullet">
    ///   <item>Keys containing <c>__</c> are split into segments, each segment is PascalCased, then joined with <c>:</c>.<br/>
    ///     e.g. <c>CONNECTION_STRINGS__ESTIMATION_DB</c> → <c>ConnectionStrings:EstimationDb</c></item>
    ///   <item>Keys without <c>__</c> are returned unchanged (flat env-var style).<br/>
    ///     e.g. <c>OTEL_EXPORTER_OTLP_HEADERS</c> → <c>OTEL_EXPORTER_OTLP_HEADERS</c></item>
    /// </list>
    /// </summary>
    public static string ToConfigurationKey(string secretKey)
    {
        if (!secretKey.Contains("__"))
            return secretKey;

        return string.Join(":", secretKey
            .Split(["__"], StringSplitOptions.None)
            .Select(segment => string.Concat(
                segment.Split('_')
                       .Where(w => w.Length > 0)
                       .Select(word => char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant())
            )));
    }
}
