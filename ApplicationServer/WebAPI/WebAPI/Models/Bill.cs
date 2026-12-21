namespace WebAPI.Models;

public class Bill
{
    public int Id { get; set; }
    public Guid OwnerId { get; set; }
    public required string ProviderName { get; set; }
    public required string Description { get; set; }
    public DateOnly ServiceDate { get; set; }
    public decimal BilledAmount { get; set; }
    public decimal? SavedAmount { get; set; }
    public BillStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public required string FileName { get; set; } // random blob name; the user's own file name isn't kept
    public required string FileType { get; set; } // application/pdf, image/jpeg or image/png, from the file's first bytes
}

public enum BillStatus
{
    Uploaded,
    Reviewing,
    Negotiating,
    Resolved,
}
