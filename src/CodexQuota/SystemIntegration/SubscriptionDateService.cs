using System.Globalization;
using System.Security;
using Microsoft.Win32;

namespace CodexQuota.SystemIntegration;

public interface ISubscriptionDateStore
{
    string? ReadRechargeDate();
    void WriteRechargeDate(string value);
    void DeleteRechargeDate();
}

public sealed class RegistrySubscriptionDateStore : ISubscriptionDateStore
{
    private const string PreferencesKeyPath = @"Software\CodexQuota";
    private const string RechargeDateValueName = "RechargeDate";

    public string? ReadRechargeDate()
    {
        using var key = Registry.CurrentUser.OpenSubKey(
            PreferencesKeyPath,
            writable: false);
        return key?.GetValue(RechargeDateValueName) as string;
    }

    public void WriteRechargeDate(string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(
            PreferencesKeyPath,
            writable: true);
        key.SetValue(RechargeDateValueName, value, RegistryValueKind.String);
    }

    public void DeleteRechargeDate()
    {
        using var key = Registry.CurrentUser.OpenSubKey(
            PreferencesKeyPath,
            writable: true);
        key?.DeleteValue(RechargeDateValueName, throwOnMissingValue: false);
    }
}

public sealed class SubscriptionDateService
{
    private const string StorageFormat = "yyyy-MM-dd";
    private readonly ISubscriptionDateStore _store;

    public SubscriptionDateService(ISubscriptionDateStore store)
    {
        _store = store;
        RechargeDate = ReadRechargeDateSafely();
    }

    public DateOnly? RechargeDate { get; private set; }

    public DateOnly? EstimatedExpiryDate => RechargeDate?.AddMonths(1);

    public void SetRechargeDate(DateOnly date)
    {
        _store.WriteRechargeDate(date.ToString(StorageFormat, CultureInfo.InvariantCulture));
        RechargeDate = date;
    }

    public void ClearRechargeDate()
    {
        _store.DeleteRechargeDate();
        RechargeDate = null;
    }

    private DateOnly? ReadRechargeDateSafely()
    {
        string? value;
        try
        {
            value = _store.ReadRechargeDate();
        }
        catch (Exception error) when (
            error is IOException or UnauthorizedAccessException or SecurityException)
        {
            return null;
        }

        return DateOnly.TryParseExact(
            value,
            StorageFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date)
            ? date
            : null;
    }
}
