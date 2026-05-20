namespace Argos.Models;

public class BlockStatus
{
    public bool IpBlocked { get; set; }
    public string? IpReason { get; set; }
    public bool UserBlocked { get; set; }
    public string? UserReason { get; set; }
    public bool Blocked { get; set; }
    public string? BlockReason { get; set; }
}
