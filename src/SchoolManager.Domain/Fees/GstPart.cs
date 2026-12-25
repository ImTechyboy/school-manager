using SchoolManager.Domain.Amounts;

namespace SchoolManager.Domain.Fees;

/// <summary>The GST inside one line of a receipt (DEC-70).</summary>
public static class GstPart
{
    /// <summary>
    /// The GST for all the money paid on the fee so far, less the GST in its earlier lines. So the lines never
    /// add up to more than the fee's GST, and the line that finishes the fee completes it.
    /// </summary>
    /// <param name="fee">The whole fee, with its GST.</param>
    /// <param name="paidBefore">Paid on this fee by the lines that still count.</param>
    /// <param name="gstBefore">The GST in those lines.</param>
    public static Money Of(Money line, Money fee, Money gst, Money paidBefore, Money gstBefore)
    {
        if (gst == Money.Zero)
        {
            return Money.Zero;
        }

        var part = Rounding.Share(gst, paidBefore + line, fee) - gstBefore;

        return part < Money.Zero ? Money.Zero : part > line ? line : part;
    }
}
