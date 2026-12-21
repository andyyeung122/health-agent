namespace WebAPI.Models;

public class BillLineItem
{
    public int Id { get; set; }
    public int BillId { get; set; }
    public required string Description { get; set; }
    public decimal Amount { get; set; }
}
