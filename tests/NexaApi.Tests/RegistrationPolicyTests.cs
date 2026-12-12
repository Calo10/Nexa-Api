using Microsoft.Extensions.Configuration;
using NexaApi.Services;
using Xunit;

namespace NexaApi.Tests;

public class RegistrationPolicyTests
{
    private static IConfiguration Cfg(string? value) =>
        new ConfigurationBuilder().AddInMemoryCollection(value is null ? new Dictionary<string, string?>() : new() { ["Registration:PublicEnabled"] = value }).Build();

    [Theory]
    [InlineData(null, true)]      // default: open (development)
    [InlineData("true", true)]
    [InlineData("false", false)]  // production switch
    public void New_users_are_allowed_only_when_public_registration_is_open(string? value, bool expected) =>
        Assert.Equal(expected, RegistrationPolicy.AllowsNewUsers(Cfg(value)));
}
