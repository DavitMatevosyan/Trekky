using System.Buffers.Text;
using System.Text.Json;

namespace Trekky.Modules.Links.Application.DocLinks;

/// <summary>
/// Keyset position in a list of links, oldest first: the last link's id (UUIDv7, so ordered by creation). Opaque to
/// clients (base64url JSON), so the ordering can change without breaking the API.
/// </summary>
internal sealed record LinkCursor(Guid Id)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 100;

    public string Encode() => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new Wire(Id)));

    public static bool TryDecode(string? value, out LinkCursor? cursor)
    {
        cursor = null;
        if (string.IsNullOrEmpty(value))
        {
            return true;
        }

        try
        {
            var wire = JsonSerializer.Deserialize<Wire>(Base64Url.DecodeFromChars(value));
            if (wire is null || wire.I == Guid.Empty)
            {
                return false;
            }

            cursor = new LinkCursor(wire.I);
            return true;
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            return false;
        }
    }

    private sealed record Wire(Guid I);
}
