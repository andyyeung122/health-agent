namespace WebAPI.Models;

public class Bill
{
    public int Id { get; set; }
    public required string ProviderName { get; set; }
    public required string Description { get; set; }
    public DateOnly ServiceDate { get; set; }
    public decimal BilledAmount { get; set; }
    public decimal? SavedAmount { get; set; }
    public BillStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public enum BillStatus
{
    Uploaded,
    Reviewing,
    Negotiating,
    Resolved,
}
