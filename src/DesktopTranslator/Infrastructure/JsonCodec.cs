using System.Text.Encodings.Web;
using System.Text.Json;

namespace DesktopTranslator
{
    public static class JsonCodec
    {
        public static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            IncludeFields = true,
            PropertyNameCaseInsensitive = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };
    }
}
