namespace Nexora.Payments.Domain;

/// <summary>Integer-paise money math so the split can never lose a paisa to
/// rounding: educator share is floored, commission is the exact remainder,
/// and the two ALWAYS sum to the snapshot (P6 invariant, asserted by callers).</summary>
public static class Money
{
    /// <summary>Exact conversion only: sub-paise precision (>2 decimals) is a data
    /// bug upstream (Catalog validates PrecisionScale) — throw, never truncate money.</summary>
    public static long ToPaise(decimal rupees)
    {
        var paise = rupees * 100m;
        if (decimal.Truncate(paise) != paise)
            throw new ArgumentException($"Amount {rupees} has sub-paise precision.", nameof(rupees));
        return (long)paise;
    }

    public static decimal ToRupees(long paise) => paise / 100m;

    public static (long EducatorSharePaise, long CommissionPaise) Split(long amountPaise, decimal commissionPct)
    {
        if (commissionPct is < 0m or > 1m)
            throw new ArgumentOutOfRangeException(nameof(commissionPct));

        var educatorShare = (long)Math.Floor(amountPaise * (1m - commissionPct));
        var commission = amountPaise - educatorShare;
        return (educatorShare, commission);
    }
}
