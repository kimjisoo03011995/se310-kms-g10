using System.Globalization;
using Kms.Web.Attendance;
using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace Kms.Web.School;

public sealed class BillingService(KmsDbContext db, AttendanceScope scope, IConfiguration config)
{
    private const decimal MaxAmount = 9999999999999m;

    public async Task<long> Issue(long actor, long studentId, DateOnly month, int plannedMeals,
        decimal surcharge, CancellationToken ct)
    {
        if (month.Day != 1 || month.Year is < 2000 or > 2100 || plannedMeals < 0 ||
            plannedMeals > DateTime.DaysInMonth(month.Year, month.Month) || !ValidAmount(surcharge))
            throw new AttendanceFailure(400, "Kiểm tra kỳ, số ngày ăn dự kiến và phụ phí nguyên đồng.");
        var existing = await db.FeeInvoices.Where(x => x.StudentId == studentId && x.BillingMonth == month)
            .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
        if (existing is not null) return existing.Value;
        var end = month.AddMonths(1).AddDays(-1);
        var room = await (from placement in db.StudentPlacements
                          join classroom in db.Classrooms on placement.ClassroomId equals classroom.Id
                          where placement.StudentId == studentId && placement.StartsOn <= end &&
                              (placement.EndsOn == null || placement.EndsOn >= month)
                          orderby placement.StartsOn descending, placement.Id descending
                          select classroom).FirstOrDefaultAsync(ct)
            ?? throw new AttendanceFailure(400, "Trẻ chưa được xếp lớp trong kỳ này.");
        await using var tx = await scope.LockClass(room.Id, ct);
        existing = await db.FeeInvoices.Where(x => x.StudentId == studentId && x.BillingMonth == month)
            .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
        if (existing is not null) return existing.Value;
        var tariff = await db.FeeSchedules.Where(x => x.AgeGroupId == room.AgeGroupId && x.EffectiveFromMonth <= month)
            .OrderByDescending(x => x.EffectiveFromMonth).FirstOrDefaultAsync(ct)
            ?? throw new AttendanceFailure(400, "Chưa có biểu phí hiệu lực cho nhóm tuổi.");

        var lines = new List<InvoiceLine> { Line(InvoiceLineKind.Tuition, "Học phí", 1, tariff.TuitionAmount) };
        if (plannedMeals > 0)
            lines.Add(Line(InvoiceLineKind.PlannedMeals, "Tiền ăn dự kiến", plannedMeals, tariff.DailyMealAmount));
        if (surcharge > 0)
            lines.Add(Line(InvoiceLineKind.Surcharge, "Phụ phí", 1, surcharge));

        var previousMonth = month.AddMonths(-1);
        var refundableCharge = await (from previous in db.FeeInvoices
                                      join line in db.InvoiceLines on previous.Id equals line.FeeInvoiceId
                                      where previous.StudentId == studentId && previous.BillingMonth == previousMonth &&
                                          previous.Status != InvoiceStatus.Cancelled && line.Kind == InvoiceLineKind.PlannedMeals
                                      select line).SingleOrDefaultAsync(ct);
        if (refundableCharge is { UnitAmount: > 0 })
        {
            var closed = await (from entry in db.MealRosterEntries
                                join roster in db.MealRosters on entry.MealRosterId equals roster.Id
                                where entry.StudentId == studentId && roster.SchoolDate >= previousMonth &&
                                      roster.SchoolDate < month && roster.ClosedAtUtc != null && entry.IsRefundable &&
                                      !db.InvoiceLines.Any(x => x.RefundMealRosterId == entry.MealRosterId && x.RefundStudentId == studentId)
                                orderby roster.SchoolDate, roster.Id
                                select new { entry.MealRosterId, roster.SchoolDate })
                .Take(refundableCharge.Quantity).ToListAsync(ct);
            foreach (var item in closed)
            {
                var refund = Line(InvoiceLineKind.MealRefund,
                    $"Hoàn tiền ăn {item.SchoolDate:dd/MM/yyyy}", 1, -refundableCharge.UnitAmount);
                refund.RefundMealRosterId = item.MealRosterId;
                refund.RefundStudentId = studentId;
                lines.Add(refund);
            }
        }

        var total = lines.Sum(x => x.Quantity * x.UnitAmount);
        if (!ValidAmount(total))
            throw new AttendanceFailure(400, "Tổng hóa đơn nằm ngoài phạm vi. Kiểm tra biểu phí hoặc khoản hoàn.");
        var invoice = new FeeInvoice
        {
            Code = FormattableString.Invariant($"HP{month:yyyyMM}{studentId}"),
            StudentId = studentId, ClassroomId = room.Id, FeeScheduleId = tariff.Id, BillingMonth = month,
            Status = total == 0 ? InvoiceStatus.Paid : InvoiceStatus.Unpaid, TotalAmount = total,
            IssuedById = actor, IssuedAtUtc = scope.UtcNow
        };
        db.FeeInvoices.Add(invoice);
        await db.SaveChangesAsync(ct);
        foreach (var line in lines) line.FeeInvoiceId = invoice.Id;
        db.InvoiceLines.AddRange(lines);
        scope.Audit(actor, "billing.invoice.issue", nameof(FeeInvoice), invoice.Id, "Succeeded", scope.UtcNow);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return invoice.Id;
    }

    public async Task<string> ConfirmPayment(long actor, long invoiceId, PaymentMethod method, decimal amount,
        string? reference, CancellationToken ct)
    {
        if (!Enum.IsDefined(method)) throw new AttendanceFailure(400, "Phương thức thu không hợp lệ.");
        var bankRef = method == PaymentMethod.BankTransfer
            ? AttendanceScope.Text(reference, 128, "Mã giao dịch ngân hàng")
            : null;
        var room = await db.FeeInvoices.Where(x => x.Id == invoiceId).Select(x => (long?)x.ClassroomId)
            .SingleOrDefaultAsync(ct) ?? throw new AttendanceFailure(404, "Không tìm thấy hóa đơn.");
        await using var tx = await scope.LockClass(room, ct);
        var invoice = await db.FeeInvoices.SingleAsync(x => x.Id == invoiceId, ct);
        if (invoice.Status != InvoiceStatus.Unpaid)
            throw new AttendanceFailure(409, "Hóa đơn đã thu hoặc không còn hiệu lực.");
        if (amount != invoice.TotalAmount || amount <= 0)
            throw new AttendanceFailure(400, "Số tiền thực nhận phải khớp tổng hóa đơn.");
        if (bankRef is not null && await db.Payments.AnyAsync(x => x.BankReference == bankRef, ct))
            throw new AttendanceFailure(409, "Mã giao dịch ngân hàng đã được dùng.");
        var now = scope.UtcNow;
        var payment = new Payment
        {
            FeeInvoiceId = invoice.Id, Method = method, Amount = amount, BankReference = bankRef,
            ConfirmedById = actor, ReceivedAtUtc = now, ConfirmedAtUtc = now
        };
        db.Payments.Add(payment);
        invoice.Status = InvoiceStatus.Paid;
        await db.SaveChangesAsync(ct);
        var receipt = new Receipt { Code = $"BL{invoice.Code}", PaymentId = payment.Id, IssuedAtUtc = now };
        db.Receipts.Add(receipt);
        scope.Audit(actor, "billing.payment.confirm", nameof(FeeInvoice), invoice.Id, "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return receipt.Code;
    }

    public string? TransferQr(FeeInvoice invoice)
    {
        var bin = config["Billing:BankBin"];
        var account = config["Billing:AccountNumber"];
        if (invoice.Status != InvoiceStatus.Unpaid || invoice.TotalAmount <= 0 ||
            bin is not { Length: 6 } || !bin.All(char.IsAsciiDigit) ||
            account is not { Length: >= 1 and <= 19 } || !account.All(char.IsAsciiLetterOrDigit))
            return null;
        // NAPAS 247 merchant-presented transfer to an account. Optional bank metadata stays in configuration.
        var beneficiary = Tlv("00", bin) + Tlv("01", account);
        var provider = Tlv("00", "A000000727") + Tlv("01", beneficiary) + Tlv("02", "QRIBFTTA");
        var amount = invoice.TotalAmount.ToString("0", CultureInfo.InvariantCulture);
        var payload = "000201010212" + Tlv("38", provider) + "5303704" + Tlv("54", amount) +
            "5802VN" + Tlv("62", Tlv("08", invoice.Code)) + "6304";
        ushort crc = 0xFFFF;
        foreach (var ch in payload)
        {
            crc ^= (ushort)(ch << 8);
            for (int bit = 0; bit < 8; bit++)
                crc = (ushort)((crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1);
        }
        using var data = QRCodeGenerator.GenerateQrCode(payload + crc.ToString("X4", CultureInfo.InvariantCulture),
            QRCodeGenerator.ECCLevel.M);
        return "data:image/png;base64," + Convert.ToBase64String(new PngByteQRCode(data).GetGraphic(6));
    }

    public static bool ValidAmount(decimal amount) => amount >= 0 && amount <= MaxAmount && amount == decimal.Truncate(amount);

    private static string Tlv(string tag, string value) =>
        tag + value.Length.ToString("00", CultureInfo.InvariantCulture) + value;

    private static InvoiceLine Line(InvoiceLineKind kind, string text, int quantity, decimal amount) =>
        new() { Kind = kind, Description = text, Quantity = quantity, UnitAmount = amount };
}
