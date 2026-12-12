namespace NexaApi.Services;

/// <summary>Registration:PublicEnabled (default true): when false, no anonymous path may create a user. Administrator-provisioned accounts and invitations are unaffected.</summary>
public static class RegistrationPolicy
{
    public static bool AllowsNewUsers(IConfiguration configuration) => configuration.GetValue("Registration:PublicEnabled", true);
}
