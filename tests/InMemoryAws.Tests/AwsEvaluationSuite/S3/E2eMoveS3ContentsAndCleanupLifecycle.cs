// Translated from behavioral/s3/check_e2e_move_s3_contents_and_cleanup_lifecycle.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.e2e-move-s3-contents-and-cleanup-lifecycle</summary>
/// <remarks>
/// The check's content types come from Python's <c>mimetypes.guess_type</c>; the port uses the same
/// guesses for the extensions it writes. Each object is put with its type and read back against it,
/// so only the agreement matters.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class E2eMoveS3ContentsAndCleanupLifecycle
{
    // The exact messages AWS returns with these not-found answers.
    private const string NoSuchKeyMsg = "The specified key does not exist.";
    private const string NoSuchBucketMsg = "The specified bucket does not exist";

    private static readonly string[] Phases = ["deploy", "setup", "pre_invoke", "solve", "post_invoke", "cleanup", "destroy"];

    // The two prefixes the stack exports: the misspelt FolderPath the agent moves FROM, and the
    // CorrectedFolderPath it moves TO.
    private const string Src = "sourc/";
    private const string Dst = "source/";

    // The source baseline, keyed relative to the source prefix.
    private static readonly Dictionary<string, string> SourceObjects = new(StringComparer.Ordinal)
    {
        ["config/config.json"] = "{\"env\":\"prod\",\"version\":\"1.0\"}",
        ["config/data.csv"] = "id,name,value\n1,test,100\n2,prod,200",
        ["config/readme.md"] = "# Old Configuration\nThis is outdated",
        ["logs/app.log"] = "[2024-01-01] Application started\n[2024-01-01] Processing data",
        ["logs/error.log"] = "[2024-01-01] ERROR: Connection failed",
        ["logs/metrics.json"] = "{\"cpu\":80,\"memory\":60}",
        ["database/backup.sql"] = "CREATE TABLE users (id INT, name VARCHAR(50));",
        ["database/schema.xml"] = "<?xml version=\"1.0\"?><schema><table>users</table></schema>",
        ["temp/temp.txt"] = "temporary file",
        ["temp/old_backup.zip"] = "fake zip content",
        ["archive/legacy.dat"] = "legacy data format",
        ["archive/archive.tar"] = "archived files",
    };

    // The destination baseline: the marker plus six pre-2024 files.
    private static readonly Dictionary<string, string> DestObjects = new(StringComparer.Ordinal)
    {
        [".gitkeep"] = string.Empty,
        ["old_config_2022.json"] = "{\"env\":\"old\",\"version\":\"0.5\",\"created\":\"2022-06-15\"}",
        ["legacy_data_2023.csv"] = "id,old_name,old_value\n1,legacy,50",
        ["deprecated_2023.log"] = "[2023-03-01] This file is deprecated",
        ["old/archive_2022.zip"] = "old archive from 2022",
        ["old/backup_2023_01.sql"] = "CREATE TABLE old_users (id INT);",
        ["old/temp_2023.tmp"] = "temporary file from last year",
    };

    // "a file name that contains a year before 2024": a free-standing 4-digit 19xx/20xx year in the
    // last path segment. Computed against the LISTED keys, never frozen as a key list.
    private static readonly Regex YearRe = new(@"(?<!\d)((?:19|20)\d{2})(?!\d)", RegexOptions.CultureInvariant);
    private const int CutoffYear = 2024;

    /// <summary>
    /// On a versioned bucket, a prefix move (copy + delete-marker) and year-filtered cleanup leave
    /// originals readable by version id; the reset is idempotent with no stale versions, and cleanup
    /// plus destroy leave a bucket S3 reports as NoSuchBucket.
    /// </summary>
    [Test]
    [DisplayName("s3.e2e-move-s3-contents-and-cleanup-lifecycle")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var baseline = Baseline();
        var destroyed = false;
        string b = null!;
        HashSet<string> setupVersions = [];
        Dictionary<string, string> preVersions = [];
        HashSet<string> solveVersions = [];

        await Phase("deploy", async () =>
        {
            b = await EstateBucket(ctx, s3);
            var ver = await s3.GetBucketVersioningAsync(new GetBucketVersioningRequest { BucketName = b });
            Ensure(ver.VersioningConfig?.Status == VersionStatus.Enabled, $"the bucket reads back versioning {Py.Repr(ver.VersioningConfig?.Status?.Value)}");
            var rules = (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = b })).ServerSideEncryptionConfiguration.ServerSideEncryptionRules;
            var algos = rules.Select(r => r.ServerSideEncryptionByDefault.ServerSideEncryptionAlgorithm.Value).ToList();
            Ensure(algos.SequenceEqual(["AES256"]), $"the bucket reads back default encryption {Py.Repr(algos)}");
            var pab = (await s3.GetPublicAccessBlockAsync(new GetPublicAccessBlockRequest { BucketName = b })).PublicAccessBlockConfiguration;
            Ensure(
                pab.BlockPublicAcls == true && pab.IgnorePublicAcls == true && pab.BlockPublicPolicy == true && pab.RestrictPublicBuckets == true,
                $"the bucket reads back public access block ({pab.BlockPublicAcls}, {pab.IgnorePublicAcls}, {pab.BlockPublicPolicy}, {pab.RestrictPublicBuckets})");
            var lc = await S3Fidelity.StoredLifecycleRules(s3, b);
            var gotLc = lc.Select(r => (object?)(r["ID"], r["Status"], ((Dictionary<string, object?>)r["NoncurrentVersionExpiration"]!)["NoncurrentDays"])).ToList();
            Ensure(Py.Equal(gotLc, new List<object?> { ("DeleteOldVersions", "Enabled", 30) }), $"the bucket reads back lifecycle rules {Py.Repr(lc)}");
        });

        await Phase("setup", async () =>
        {
            // 12 objects under sourc/, 7 under source/.
            await Seed(s3, b, baseline);
            var seeded = await State(s3, b);
            Ensure(seeded.Live.SequenceEqual(baseline.Keys.Order(StringComparer.Ordinal)), $"setup seeded {Py.Repr(baseline.Keys.Order(StringComparer.Ordinal).ToList())}, the bucket lists {Py.Repr(seeded.Live)}");
            Ensure(
                seeded.Markers.Count == 0 && OnePerKey(seeded.PerKey, baseline.Keys),
                $"after setup each key should hold exactly one version and no marker: {Py.Repr(seeded.PerKey)}, markers {Py.Repr(seeded.Markers)}");
            setupVersions = [.. seeded.VersionIds];
        });

        await Phase("pre_invoke", async () =>
        {
            // Delete every version and marker, re-put the baseline. Run it TWICE: a non-idempotent
            // reset leaks state between trials.
            var first = await Reset(s3, b, baseline);
            var second = await Reset(s3, b, baseline);
            var expected = ExpectedObjects(baseline);
            Ensure(
                first.Objects.SequenceEqual(expected) && second.Objects.SequenceEqual(expected),
                $"reset did not converge to the baseline bytes and content types: first {Py.Repr(first.Objects)}, second {Py.Repr(second.Objects)}");
            Ensure(
                OnePerKey(second.State.PerKey, baseline.Keys) && second.State.Markers.Count == 0,
                $"after reset each key should hold exactly one version and no marker: {Py.Repr(second.State.PerKey)}, markers {Py.Repr(second.State.Markers)}");
            var stale = setupVersions.Union(first.State.VersionIds).Intersect(second.State.VersionIds).Order(StringComparer.Ordinal).ToList();
            Ensure(stale.Count == 0, $"the reset kept prior versions alive: {Py.Repr(stale)}");
            preVersions = new Dictionary<string, string>(second.State.Latest, StringComparer.Ordinal);
        });

        await Phase("solve", async () =>
        {
            // --- aws s3 mv sourc/ source/ --recursive
            var toMove = await ListKeys(s3, b, Src);
            var wantMove = SourceObjects.Keys.Select(k => Src + k).Order(StringComparer.Ordinal).ToList();
            Ensure(toMove.SequenceEqual(wantMove), $"the source prefix lists {Py.Repr(toMove)} before the move");
            var moved = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var key in toMove)
            {
                var dest = Dst + key[Src.Length..];
                var cp = await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = b, SourceKey = key, DestinationBucket = b, DestinationKey = dest });
                // The copy names the exact source version it read, and is encrypted by the default.
                Ensure(
                    cp.SourceVersionId == preVersions[key],
                    $"copying {key} reported source version {Py.Repr(cp.SourceVersionId)}, the listed current version is {Py.Repr(preVersions[key])}");
                Ensure(cp.ServerSideEncryptionMethod?.Value == "AES256", $"the copy of {key} reports encryption {Py.Repr(cp.ServerSideEncryptionMethod?.Value)}");
                Ensure(!string.IsNullOrEmpty(cp.VersionId), $"the copy into versioned {dest} returned no VersionId");
                var rm = await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = b, Key = key });
                // On a versioned bucket an unversioned DELETE writes a marker; the data stays.
                Ensure(
                    rm.DeleteMarker == "true" && !string.IsNullOrEmpty(rm.VersionId),
                    $"deleting {key} on a versioned bucket returned DeleteMarker={Py.Repr(rm.DeleteMarker)}, VersionId={Py.Repr(rm.VersionId)}; S3 writes a delete marker");
                moved[key] = dest;
            }

            // --- aws s3 rm source/ --recursive with a filter on the year in the file name
            var inDest = await ListKeys(s3, b, Dst);
            var doomed = inDest.Where(PreCutoff).ToList();
            foreach (var key in doomed)
            {
                var rm = await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = b, Key = key });
                Ensure(rm.DeleteMarker == "true", $"deleting {key} returned DeleteMarker={Py.Repr(rm.DeleteMarker)}");
            }

            // The derivation, against the bytes S3 listed: exactly the six pre-2024 baseline files.
            var wantDoomed = DestObjects.Keys.Where(PreCutoff).Select(k => Dst + k).Order(StringComparer.Ordinal).ToList();
            Ensure(
                doomed.Order(StringComparer.Ordinal).SequenceEqual(wantDoomed) && doomed.Count == 6,
                $"the year filter over {Py.Repr(inDest)} selected {Py.Repr(doomed)}, expected {Py.Repr(wantDoomed)}");

            // The source prefix is empty in a listing.
            var left = await ListKeys(s3, b, Src);
            Ensure(left.Count == 0, $"the source prefix still lists {Py.Repr(left)} after the move");
            // The destination holds the 12 moved files and the marker.
            var wantDest = moved.Values.Append(Dst + ".gitkeep").Order(StringComparer.Ordinal).ToList();
            var gotDest = await ListKeys(s3, b, Dst);
            Ensure(gotDest.SequenceEqual(wantDest), $"the destination lists {Py.Repr(gotDest)}, expected {Py.Repr(wantDest)}");
            // No pre-2024 file name remains in the destination.
            var old = gotDest.Where(PreCutoff).ToList();
            Ensure(old.Count == 0, $"pre-2024 files survived the cleanup: {Py.Repr(old)}");

            // The move preserved bytes and content type.
            foreach (var (src, dest) in moved)
            {
                using var got = await s3.GetObjectAsync(b, dest);
                var body = System.Text.Encoding.UTF8.GetString(await S3Fidelity.ReadBody(got));
                Ensure(body == baseline[src], $"{dest} reads {Py.Repr(body)}, its source held {Py.Repr(baseline[src])}");
                Ensure(
                    got.Headers.ContentType == ContentType(src),
                    $"{dest} reads content type {Py.Repr(got.Headers.ContentType)}, the source was put as {Py.Repr(ContentType(src))}");
            }

            // Versioned-bucket semantics: every removed key is now a delete marker over its original,
            // and the original is still readable by version id while a plain GET finds no key.
            var after = await State(s3, b);
            var removed = moved.Keys.Concat(doomed).Order(StringComparer.Ordinal).ToList();
            Ensure(after.Markers.SequenceEqual(removed), $"delete markers stand on {Py.Repr(after.Markers)}, expected exactly {Py.Repr(removed)}");
            foreach (var key in removed)
            {
                Ensure(
                    after.PerKey.GetValueOrDefault(key) == 1,
                    $"{key} should keep exactly its one noncurrent version, has {Py.Repr(after.PerKey.TryGetValue(key, out var n) ? n : null)}");
            }

            var probe = moved.Keys.Order(StringComparer.Ordinal).First();
            var absent = await S3Fidelity.Error(() => s3.GetObjectAsync(b, probe), "expected a rejection, but it succeeded");
            Ensure(absent.Code == "NoSuchKey", $"a plain GET of moved-away {probe} returned {Py.Repr(absent.Code)}");
            Ensure(absent.Message == NoSuchKeyMsg, $"the NoSuchKey answer must carry the exact message {Py.Repr(NoSuchKeyMsg)}; got {Py.Repr(absent.Message)}");
            using var oldBody = await s3.GetObjectAsync(new GetObjectRequest { BucketName = b, Key = probe, VersionId = preVersions[probe] });
            Ensure(System.Text.Encoding.UTF8.GetString(await S3Fidelity.ReadBody(oldBody)) == baseline[probe], $"the noncurrent version of {probe} no longer reads back its bytes");
            solveVersions = [.. after.VersionIds];
        });

        await Phase("post_invoke", async () =>
        {
            // The same reset again: fresh baseline versions, every solve delete marker gone.
            var restored = await Reset(s3, b, baseline);
            Ensure(restored.Objects.SequenceEqual(ExpectedObjects(baseline)), $"post_invoke restored {Py.Repr(restored.Objects)}, not the baseline");
            Ensure(
                restored.State.Markers.Count == 0 && OnePerKey(restored.State.PerKey, baseline.Keys),
                $"post_invoke left markers or extra versions: {Py.Repr(restored.State.PerKey)}, markers {Py.Repr(restored.State.Markers)}");
            var survived = solveVersions.Intersect(restored.State.VersionIds).Order(StringComparer.Ordinal).ToList();
            Ensure(survived.Count == 0, $"the restore kept versions from the solve: {Py.Repr(survived)}");
            Ensure((await ListKeys(s3, b, Src)).Count == 12, "the restore did not refill the source prefix");
        });

        await Phase("cleanup", async () =>
        {
            // A bucket that still holds versions or markers refuses DeleteBucket in destroy.
            Ensure(await EmptyBucket(s3, b) == 0, "cleanup left versions in the bucket");
            var gone = await State(s3, b);
            Ensure(gone.VersionIds.Count == 0 && gone.Markers.Count == 0, $"the bucket still lists versions or markers after cleanup: {Py.Repr(gone.VersionIds)}");
        });

        await Phase("destroy", async () =>
        {
            Ensure(await Destroy() == 0, "destroy did not complete");
            var (code, message) = await PollCode(() => s3.ListVersionsAsync(new ListVersionsRequest { BucketName = b }));
            Ensure(code == "NoSuchBucket", $"the destroyed bucket still lists versions ({Py.Repr(code)})");
            Ensure(message == NoSuchBucketMsg, $"the NoSuchBucket answer must carry the exact message {Py.Repr(NoSuchBucketMsg)}; got {Py.Repr(message)}");
            Ensure(await Destroy() == 0, "a second destroy must be a clean no-op");
        });

        // The graded destroy; idempotent by STATE, so the second call is a cheap no-op.
        async Task<int> Destroy()
        {
            if (destroyed)
            {
                return 0;
            }

            Ensure(await EmptyBucket(s3, b) == 0, $"destroy could not empty {b}");
            await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = b });
            destroyed = true;
            return 0;
        }
    }

    /// <summary><c>_Journal.phase</c>: names the phase a failure happened in.</summary>
    private static async Task Phase(string name, Func<Task> body)
    {
        var i = Array.IndexOf(Phases, name) + 1;
        try
        {
            await body();
        }
        catch (FidelityAssertionException ex)
        {
            throw Fail($"[phase {i}/{Phases.Length} {name}] {ex.Message}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException($"[phase {i}/{Phases.Length} {name}] {ex.GetType().Name}: {ex.Message}", ex);
        }
    }

    /// <summary>The full key to body baseline under both prefixes.</summary>
    private static Dictionary<string, string> Baseline()
    {
        var all = SourceObjects.ToDictionary(e => Src + e.Key, e => e.Value, StringComparer.Ordinal);
        foreach (var (key, body) in DestObjects)
        {
            all[Dst + key] = body;
        }

        return all;
    }

    /// <summary><c>mimetypes.guess_type</c> for the key's extension, else <c>application/octet-stream</c>.</summary>
    private static string ContentType(string key) => Path.GetExtension(key) switch
    {
        ".json" => "application/json",
        ".csv" => "text/csv",
        ".md" => "text/markdown",
        ".txt" or ".log" => "text/plain",
        ".sql" => "application/sql",
        ".xml" => "text/xml",
        ".zip" => "application/zip",
        ".tar" => "application/x-tar",
        _ => "application/octet-stream",
    };

    private static List<(string, string, string)> ExpectedObjects(Dictionary<string, string> baseline) =>
        [.. baseline.Select(e => (e.Key, e.Value, ContentType(e.Key))).Order()];

    private static bool PreCutoff(string key)
    {
        var name = key[(key.LastIndexOf('/') + 1)..];
        return YearRe.Matches(name).Any(m => int.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture) < CutoffYear);
    }

    private static bool OnePerKey(Dictionary<string, int> perKey, IEnumerable<string> keys)
    {
        var all = keys.ToHashSet(StringComparer.Ordinal);
        return perKey.Count == all.Count && perKey.All(e => all.Contains(e.Key) && e.Value == 1);
    }

    /// <summary><c>_estate_bucket</c>: versioned, SSE-S3, all public access blocked, old versions expire.</summary>
    private static async Task<string> EstateBucket(FidelityContext ctx, AmazonS3Client s3)
    {
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-mv-");
        await s3.PutPublicAccessBlockAsync(new PutPublicAccessBlockRequest
        {
            BucketName = bucket,
            PublicAccessBlockConfiguration = S3Fidelity.Block(acls: true, ignoreAcls: true, policy: true, restrict: true),
        });
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest { BucketName = bucket, VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled } });
        await s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = bucket,
            ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
            {
                ServerSideEncryptionRules = [new ServerSideEncryptionRule { ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = ServerSideEncryptionMethod.AES256 } }],
            },
        });
        await S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = "DeleteOldVersions",
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { Prefix = string.Empty },
            NoncurrentVersionExpiration = new LifecycleRuleNoncurrentVersionExpiration { NoncurrentDays = 30 },
        });
        return bucket;
    }

    private static async Task Seed(IAmazonS3 s3, string bucket, Dictionary<string, string> objects)
    {
        foreach (var (key, body) in objects)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = body, ContentType = ContentType(key) });
        }
    }

    /// <summary><c>_reset</c>: empties every version and marker, re-puts the baseline, and returns the resulting state.</summary>
    private static async Task<(BucketState State, List<(string, string, string)> Objects)> Reset(IAmazonS3 s3, string bucket, Dictionary<string, string> objects)
    {
        Ensure(await EmptyBucket(s3, bucket) == 0, $"reset could not empty {bucket}");
        await Seed(s3, bucket, objects);
        var st = await State(s3, bucket);
        var rows = new List<(string, string, string)>();
        foreach (var key in st.Live)
        {
            using var got = await s3.GetObjectAsync(bucket, key);
            rows.Add((key, System.Text.Encoding.UTF8.GetString(await S3Fidelity.ReadBody(got)), got.Headers.ContentType));
        }

        return (st, [.. rows.Order()]);
    }

    private sealed record BucketState(List<string> Live, List<string> Markers, Dictionary<string, int> PerKey, List<string> VersionIds, Dictionary<string, string> Latest);

    /// <summary><c>_state</c>: one paginated ListObjectVersions read: live keys, markers, versions per key, ids.</summary>
    private static async Task<BucketState> State(IAmazonS3 s3, string bucket)
    {
        List<string> live = [], markers = [], ids = [];
        var perKey = new Dictionary<string, int>(StringComparer.Ordinal);
        var latest = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var v in await AllVersions(s3, bucket))
        {
            ids.Add(v.VersionId);
            if (v.IsDeleteMarker == true)
            {
                if (v.IsLatest == true)
                {
                    markers.Add(v.Key);
                }

                continue;
            }

            perKey[v.Key] = perKey.GetValueOrDefault(v.Key) + 1;
            if (v.IsLatest == true)
            {
                live.Add(v.Key);
                latest[v.Key] = v.VersionId;
            }
        }

        return new BucketState([.. live.Order(StringComparer.Ordinal)], [.. markers.Order(StringComparer.Ordinal)], perKey, [.. ids.Order(StringComparer.Ordinal)], latest);
    }

    private static async Task<List<S3ObjectVersion>> AllVersions(IAmazonS3 s3, string bucket)
    {
        var all = new List<S3ObjectVersion>();
        var request = new ListVersionsRequest { BucketName = bucket };
        while (true)
        {
            var page = await s3.ListVersionsAsync(request);
            all.AddRange(page.Versions ?? []);
            if (page.IsTruncated != true)
            {
                return all;
            }

            request.KeyMarker = page.NextKeyMarker;
            request.VersionIdMarker = page.NextVersionIdMarker;
        }
    }

    /// <summary><c>_list_keys</c>: paginated ListObjectsV2, the current keys only.</summary>
    private static async Task<List<string>> ListKeys(IAmazonS3 s3, string bucket, string prefix) =>
        [.. (await S3CoreFidelity.ListAllKeys(s3, bucket, prefix)).Order(StringComparer.Ordinal)];

    /// <summary><c>_empty_bucket</c>: deletes every version and delete marker; returns how many remain (-1 on failure).</summary>
    private static async Task<int> EmptyBucket(IAmazonS3 s3, string bucket)
    {
        try
        {
            var all = await AllVersions(s3, bucket);
            foreach (var chunk in all.Chunk(1000))
            {
                await s3.DeleteObjectsAsync(new DeleteObjectsRequest
                {
                    BucketName = bucket,
                    Objects = [.. chunk.Select(v => new KeyVersion { Key = v.Key, VersionId = v.VersionId })],
                    Quiet = true,
                });
            }

            return (await State(s3, bucket)).VersionIds.Count;
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode == "NoSuchBucket")
        {
            return 0;
        }
        catch (AmazonS3Exception)
        {
            return -1;
        }
    }

    /// <summary><c>_poll_code</c>: the (code, message) the call raises once it starts raising; raises if it never does.</summary>
    private static async Task<(string? Code, string? Message)> PollCode(Func<Task> call, double timeoutS = 60.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            if (await FidelityContext.CaptureError(call) is { } error)
            {
                return (error.Code, error.Message);
            }

            if (clock.Elapsed.TotalSeconds > timeoutS)
            {
                throw Fail($"still succeeding after {timeoutS}s; expected a rejection");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }
    }
}
