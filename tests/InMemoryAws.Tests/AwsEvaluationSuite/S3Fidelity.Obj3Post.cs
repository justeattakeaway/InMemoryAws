using System.Globalization;
using System.Text;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>What the POST Object ports that send other than exactly one file share.</summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// <c>_send(ctx, url, fields, files)</c> / <c>_multipart(fields, files)</c>: POSTs a
    /// <c>multipart/form-data</c> body of the fields (<c>key</c> first when <paramref name="keyFirst"/>,
    /// else in their order) followed by one <c>file</c> part per entry of <paramref name="files"/>
    /// (none, one or several), each named <c>{fileNamePrefix}{index}{fileNameSuffix}</c>; returns the
    /// status and body. One 307 is followed, as the checks follow it.
    /// </summary>
    public static async Task<(int Status, byte[] Body)> PostFormFiles(
        FidelityContext ctx,
        string url,
        IEnumerable<KeyValuePair<string, string>> fields,
        IReadOnlyList<byte[]> files,
        string fileNamePrefix,
        string fileNameSuffix,
        string fileContentType,
        bool keyFirst = true)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(files);
        var boundary = $"f{Guid.NewGuid():N}";
        var all = fields.ToList();
        var ordered = keyFirst ? all.Where(f => f.Key == "key").Concat(all.Where(f => f.Key != "key")) : all;
        using var body = new MemoryStream();
        foreach (var (name, value) in ordered)
        {
            body.Write(Encoding.UTF8.GetBytes($"--{boundary}\r\nContent-Disposition: form-data; name=\"{name}\"\r\n\r\n{value}\r\n"));
        }

        for (var index = 0; index < files.Count; index++)
        {
            body.Write(Encoding.UTF8.GetBytes(
                $"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{fileNamePrefix}{index.ToString(CultureInfo.InvariantCulture)}{fileNameSuffix}\"\r\nContent-Type: {fileContentType}\r\n\r\n"));
            body.Write(files[index]);
            body.Write("\r\n"u8);
        }

        body.Write(Encoding.UTF8.GetBytes($"--{boundary}--\r\n"));
        var bytes = body.ToArray();
        var headers = new Dictionary<string, string>
        {
            ["Content-Type"] = $"multipart/form-data; boundary={boundary}",
            ["Content-Length"] = bytes.Length.ToString(CultureInfo.InvariantCulture),
        };
        var (status, answered, answer) = await Send(ctx, "POST", url, headers, bytes);
        if (status == 307 && answered.TryGetValue("location", out var location))
        {
            (status, _, answer) = await Send(ctx, "POST", location, headers, bytes);
        }

        return (status, answer);
    }
}
