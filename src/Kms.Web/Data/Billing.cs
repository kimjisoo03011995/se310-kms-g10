using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Data;

public enum InvoiceStatus { Unpaid, Paid, Cancelled }
public enum InvoiceLineKind { Tuition, PlannedMeals, MealRefund, Surcharge }
public enum PaymentMethod { BankTransfer, Cash }

public sealed class FeeSchedule
{
    public long Id { get; set; }
    public long AgeGroupId { get; set; }
    public DateOnly EffectiveFromMonth { get; set; }
    [Precision(15, 0)] public decimal TuitionAmount { get; set; }
    [Precision(15, 0)] public decimal DailyMealAmount { get; set; }
}

public sealed class FeeInvoice
{
    public long Id { get; set; }
    [MaxLength(64)] public required string Code { get; set; }
    public long StudentId { get; set; }
    public long ClassroomId { get; set; }
    public long FeeScheduleId { get; set; }
    public DateOnly BillingMonth { get; set; }
    public InvoiceStatus Status { get; set; }
    [Precision(15, 0)] public decimal TotalAmount { get; set; }
    public long IssuedById { get; set; }
    public DateTime IssuedAtUtc { get; set; }
}

public sealed class InvoiceLine
{
    public long Id { get; set; }
    public long FeeInvoiceId { get; set; }
    public InvoiceLineKind Kind { get; set; }
    [MaxLength(200)] public required string Description { get; set; }
    public int Quantity { get; set; }
    [Precision(15, 0)] public decimal UnitAmount { get; set; }
    public long? RefundMealRosterId { get; set; }
    public long? RefundStudentId { get; set; }
}

public sealed class Payment
{
    public long Id { get; set; }
    public long FeeInvoiceId { get; set; }
    public PaymentMethod Method { get; set; }
    [Precision(15, 0)] public decimal Amount { get; set; }
    [MaxLength(128)] public string? BankReference { get; set; }
    public long ConfirmedById { get; set; }
    public DateTime ReceivedAtUtc { get; set; }
    public DateTime ConfirmedAtUtc { get; set; }
}

public sealed class Receipt
{
    public long Id { get; set; }
    public long PaymentId { get; set; }
    [MaxLength(64)] public required string Code { get; set; }
    public DateTime IssuedAtUtc { get; set; }
}
