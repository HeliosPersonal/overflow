using Overflow.Common.CommonExtensions;

namespace Overflow.UnitTests;

public class InfisicalSecretKeysTests
{
    [Theory]
    [InlineData("CONNECTION_STRINGS__ESTIMATION_DB", "ConnectionStrings:EstimationDb")]
    [InlineData("KEYCLOAK_OPTIONS__URL", "KeycloakOptions:Url")]
    [InlineData("OTEL_EXPORTER_OTLP_HEADERS", "OTEL_EXPORTER_OTLP_HEADERS")]
    public void ToConfigurationKey_MapsScreamingSnakeCase(string secret, string expected)
    {
        Assert.Equal(expected, InfisicalSecretKeys.ToConfigurationKey(secret));
    }
}
