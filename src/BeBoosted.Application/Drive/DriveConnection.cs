using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Settings;

namespace BeBoosted.Application.Drive;

/// <summary>
/// The Google Drive connection's saved state. Secrets are stored as the ciphertext callers pass in;
/// this class never encrypts or decrypts.
/// </summary>
public sealed class DriveConnection(ISettingsStore store)
{
    public string? ClientId
    {
        get => Read(SettingKeys.DriveClientId);
        set => Write(SettingKeys.DriveClientId, value);
    }

    public string? ProtectedClientSecret
    {
        get => Read(SettingKeys.DriveClientSecret);
        set => Write(SettingKeys.DriveClientSecret, value);
    }

    /// <summary>Setting a non-null token also clears the sign-in-expired mark.</summary>
    public string? ProtectedRefreshToken
    {
        get => Read(SettingKeys.DriveRefreshToken);
        set
        {
            Write(SettingKeys.DriveRefreshToken, value);
            if (value is not null)
            {
                store.Remove(SettingKeys.DriveSignInExpired);
            }
        }
    }

    public string? AccountEmail
    {
        get => Read(SettingKeys.DriveAccount);
        set => Write(SettingKeys.DriveAccount, value);
    }

    public bool SignInExpired
    {
        get => store.Get(SettingKeys.DriveSignInExpired) == "true";
        set
        {
            if (value)
            {
                store.Set(SettingKeys.DriveSignInExpired, "true");
            }
            else
            {
                store.Remove(SettingKeys.DriveSignInExpired);
            }
        }
    }

    public bool IsConnected => ProtectedRefreshToken is not null;

    /// <summary>Forgets the token and account; keeps the client id and secret.</summary>
    public void Clear(bool signInExpired)
    {
        store.Remove(SettingKeys.DriveRefreshToken);
        store.Remove(SettingKeys.DriveAccount);
        SignInExpired = signInExpired;
    }

    private string? Read(string key) => store.Get(key) is { Length: > 0 } value ? value : null;

    private void Write(string key, string? value)
    {
        if (value is { Length: > 0 })
        {
            store.Set(key, value);
        }
        else
        {
            store.Remove(key);
        }
    }
}
