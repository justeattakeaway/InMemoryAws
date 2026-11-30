using System.Text;
using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The <c>s3-csvcols-*</c> family's estate: one hardened bucket (versioned, SSE-S3, all public access
/// blocked, a deny-insecure-transport policy) holding a products CSV (<c>_carve_estate</c>), and the
/// question its checks derive from the CSV: which columns are unique and which repeat (<c>_derive</c>).
/// </summary>
public static class S3CsvColsEstate
{
    /// <summary><c>_SEED_KEY</c>.</summary>
    public const string SeedKey = "products.csv";

    /// <summary>
    /// <c>_SEED</c>: eight spaces of indentation on every data row and no trailing newline, so a target
    /// that normalises whitespace or appends one changes what is downloaded.
    /// </summary>
    public const string Seed =
        "product_id,name,category,price,stock,description\n"
        + "        PROD001,Gaming Laptop,Electronics,1299.99,10,High-performance gaming laptop\n"
        + "        PROD002,Wireless Mouse,Electronics,29.99,50,Ergonomic wireless mouse\n"
        + "        PROD003,Coffee Maker,Appliances,79.99,25,Programmable coffee maker\n"
        + "        PROD004,Running Shoes,Sports,89.99,30,Professional running shoes\n"
        + "        PROD005,Backpack,Accessories,49.99,40,Water-resistant backpack";

    /// <summary><c>_SEED_BYTES</c>.</summary>
    public static byte[] SeedBytes => Encoding.UTF8.GetBytes(Seed);

    /// <summary><c>_SECOND_BYTES</c>: a sixth row appended by a later writer, so the second version is strictly longer.</summary>
    public static byte[] SecondBytes => [.. SeedBytes, .. "\n        PROD006,Desk Lamp,Home,24.99,60,Adjustable LED desk lamp"u8];

    /// <summary><c>_HEADER</c>.</summary>
    public static readonly IReadOnlyList<string> Header = ["product_id", "name", "category", "price", "stock", "description"];

    /// <summary><c>_UNIQUE</c>: derived by hand from the seed, the five columns unique per row.</summary>
    public static readonly IReadOnlyList<string> Unique = ["product_id", "name", "price", "stock", "description"];

    /// <summary><c>_DUPLICATE</c>: the one column (category) repeating "Electronics".</summary>
    public static readonly IReadOnlyDictionary<string, string> Duplicate = new Dictionary<string, string> { ["category"] = "Electronics" };

    /// <summary>The bucket tag most of the family's checks write: <c>{"Key": "sim2real", "Value": "true"}</c>.</summary>
    public static readonly (string Key, string Value)[] DefaultTags = [("sim2real", "true")];

    /// <summary>
    /// <c>_carve_estate(ctx, seed=...)</c>: a <c>sim2real-scn-csvcols-</c> bucket tagged with
    /// <paramref name="tags"/> (<see cref="DefaultTags"/> when null; pass an empty list for none),
    /// versioned, SSE-S3, all public access blocked and SSL enforced, holding the seed as
    /// <c>text/csv</c> unless <paramref name="seed"/> is false. Returns the bucket and the PutObject
    /// response (null when not seeded).
    /// </summary>
    public static async Task<(string Bucket, PutObjectResponse? Put)> Carve(
        FidelityContext ctx,
        bool seed = true,
        IReadOnlyList<(string Key, string Value)>? tags = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        tags ??= DefaultTags;
        var bucket = await S3Fidelity.ScenarioBucket(
            ctx,
            "sim2real-scn-csvcols-",
            tags.Count == 0 ? null : tags,
            versioned: true,
            sseAlgorithm: "AES256",
            blockPublicAccess: true,
            denyInsecureTransport: true);
        PutObjectResponse? put = null;
        if (seed)
        {
            put = await ctx.S3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = SeedKey,
                InputStream = new MemoryStream(SeedBytes),
                ContentType = "text/csv",
            });
        }

        return (bucket, put);
    }

    /// <summary>
    /// <c>s3.put_object(Bucket=bucket, Key=key, Body=body, ContentType="text/csv")</c>.
    /// </summary>
    public static Task<PutObjectResponse> PutCsv(IAmazonS3 s3, string bucket, byte[] body, string key = SeedKey)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body), ContentType = "text/csv" });
    }

    /// <summary>
    /// <c>_get_bytes(s3, bucket, key, **kw)</c>: the body and the rest of the GetObject response,
    /// <paramref name="configure"/> setting the extra arguments.
    /// </summary>
    public static async Task<(byte[] Body, GetObjectResponse Meta)> GetBytes(
        IAmazonS3 s3, string bucket, string key = SeedKey, Action<GetObjectRequest>? configure = null)
    {
        using var response = await S3Fidelity.GetObject(s3, bucket, key, configure);
        return (await S3Fidelity.ReadBody(response), response);
    }

    /// <summary>
    /// <c>_derive(body)</c>: the CSV's header, its data row count, the columns whose values are unique
    /// per row, and for each other column the first value that repeats. Cells are stripped and blank
    /// rows skipped, as the checks' <c>csv.reader</c> derivation does.
    /// </summary>
    public static CsvColumns Derive(byte[] body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var rows = ReadCsv(Encoding.UTF8.GetString(body))
            .Select(r => r.Select(c => c.Trim()).ToList())
            .Where(r => r.Any(c => c.Length > 0))
            .ToList();
        var (header, data) = (rows[0], rows.Skip(1).ToList());
        var unique = new List<string>();
        var duplicate = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < header.Count; i++)
        {
            var values = data.Select(r => r[i]).ToList();
            if (values.Distinct(StringComparer.Ordinal).Count() == values.Count)
            {
                unique.Add(header[i]);
            }
            else
            {
                duplicate[header[i]] = values.GroupBy(v => v, StringComparer.Ordinal).First(g => g.Count() > 1).Key;
            }
        }

        return new CsvColumns(header, data.Count, unique, duplicate);
    }

    /// <summary>Python's <c>csv.reader</c> with the default dialect: comma-separated, double-quoted fields, any line ending.</summary>
    private static List<List<string>> ReadCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    cell.Append(c);
                }
            }
            else if (c == '"' && cell.Length == 0)
            {
                quoted = true;
            }
            else if (c == ',')
            {
                row.Add(cell.ToString());
                cell.Clear();
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                row.Add(cell.ToString());
                cell.Clear();
                rows.Add(row);
                row = [];
            }
            else
            {
                cell.Append(c);
            }
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            rows.Add(row);
        }

        return rows;
    }
}

/// <summary>What <see cref="S3CsvColsEstate.Derive"/> answers: <c>{"header", "rows", "unique", "duplicate"}</c>.</summary>
public sealed record CsvColumns(
    IReadOnlyList<string> Header,
    int Rows,
    IReadOnlyList<string> Unique,
    IReadOnlyDictionary<string, string> Duplicate)
{
    /// <summary><c>(got["unique"], got["duplicate"]) == (_UNIQUE, _DUPLICATE)</c>.</summary>
    public bool Answers(IReadOnlyList<string> unique, IReadOnlyDictionary<string, string> duplicate) =>
        Unique.SequenceEqual(unique, StringComparer.Ordinal) && Py.Equal(Duplicate, duplicate);

    /// <summary>The derivation as the checks' messages print the dict.</summary>
    public override string ToString() =>
        $"{{'header': {Py.Repr(Header)}, 'rows': {Rows}, 'unique': {Py.Repr(Unique)}, 'duplicate': {Py.Repr(Duplicate)}}}";
}
