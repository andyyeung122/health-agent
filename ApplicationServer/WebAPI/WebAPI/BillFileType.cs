namespace WebAPI;

// A bill's file type comes from its first bytes, never from its name or the Content-Type the client sent.
public static class BillFileType
{
    public const int HeaderLength = 8; // the longest signature below

    private static readonly (byte[] Signature, string Type)[] Signatures =
    [
        ("%PDF-"u8.ToArray(), "application/pdf"),
        ([0xFF, 0xD8, 0xFF], "image/jpeg"),
        ([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], "image/png"),
    ];

    // application/pdf, image/jpeg or image/png; null for anything else.
    public static string? Detect(ReadOnlySpan<byte> head)
    {
        foreach (var (signature, type) in Signatures)
            if (head.StartsWith(signature))
                return type;
        return null;
    }
}
