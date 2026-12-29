// Translated from behavioral/s3/check_delete_objects_reports_a_denied_version_and_an_unknown_version_each_at_its_own_entry.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-reports-a-denied-version-and-an-unknown-version-each-at-its-own-entry</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsReportsADeniedVersionAndAnUnknownVersionEachAtItsOwnEntry
{
    private const string Check = "delete-objects-reports-a-denied-version-and-an-unknown-version-each-at-its-own-entry";
    private const string Locked = "pinned/";
    private const string AbsentVersion = "Zq7wYtXcVb3nM2kLp9sRd4fGh6jKa1Ue";

    /// <summary>A version id is an opaque URL-ready token; a constant, empty or short placeholder does not match.</summary>
    private const string VersionId = "[A-Za-z0-9._-]{16,}";

    /// <summary><c>_versions(s3, bucket)</c>: every (kind, key, version id) the bucket holds, kind being 'object' or 'marker'.</summary>
    private static async Task<HashSet<(string Kind, string Key, string? VersionId)>> Versions(IAmazonS3 s3, string bucket)
    {
        var (versions, markers) = await S3Fidelity.AllVersions(s3, bucket);
        return [.. versions.Select(v => ("object", v.Key, (string?)v.VersionId)), .. markers.Select(m => ("marker", m.Key, (string?)m.VersionId))];
    }

    /// <summary><c>_until_version_delete_denied(...)</c>: bounded wait until the new bucket policy refuses a version delete under the locked prefix.</summary>
    private static async Task UntilVersionDeleteDenied(IAmazonS3 s3, string bucket, string key, string version)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var resp = await S3Fidelity.DeleteObjectsAnswer(s3, bucket, new KeyVersion { Key = key, VersionId = version });
            if (!S3VersionedBatchDeletes.NoErrors(resp))
            {
                return;
            }

            if (resp.DeletedObjects is { Count: > 0 })
            {
                throw Fail($"the warm-up version was deleted before the deny applied: {S3VersionedBatchDeletes.DeletedRepr(resp)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
        }

        throw Fail("the deny on s3:DeleteObjectVersion never refused a version delete");
    }

    /// <summary>
    /// One DeleteObjects batch carries two refusals of different causes: a policy-denied version delete
    /// (AccessDenied) and an unknown version id (NoSuchVersion), each in Errors at its own Key and VersionId,
    /// while its neighbours delete a version and stack a delete marker.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_DeleteObjects.html
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-reports-a-denied-version-and-an-unknown-version-each-at-its-own-entry")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-dobj-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);

        const string freeDrop = "loose/drop-me.txt";
        const string freeKeep = "loose/keep-me.txt";
        const string lockedVersion = Locked + "archive.txt";
        const string lockedPlain = Locked + "draft.txt";
        const string warmUp = Locked + "warm-up.txt";
        var vid = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in new[] { freeDrop, freeKeep, lockedVersion, lockedPlain, warmUp })
        {
            vid[key] = (await S3BucketCompare.Put(s3, bucket, key, Encoding.UTF8.GetBytes($"contents of {key}"))).VersionId;
            Ensure(
                S3VersionedBatchDeletes.FullMatch(VersionId, vid[key]),
                $"a versioned bucket must return a version id token for {Py.Repr(key)}, got {Py.Repr(vid[key])}");
        }

        Ensure(vid.Values.Distinct(StringComparer.Ordinal).Count() == vid.Count, $"each put must mint its own version id, got {Py.Repr(vid)}");

        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = bucket,
            Policy = S3PolicyConditionProbes.DenyPolicy(ctx, "NoVersionDeletesUnderPinned", "s3:DeleteObjectVersion", $"{bucket}/{Locked}*"),
        });
        ctx.OnCleanup(() => s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket }));
        await UntilVersionDeleteDenied(s3, bucket, warmUp, vid[warmUp]);

        var resp = await S3Fidelity.DeleteObjectsAnswer(
            s3,
            bucket,
            new KeyVersion { Key = freeDrop, VersionId = vid[freeDrop] },
            new KeyVersion { Key = lockedVersion, VersionId = vid[lockedVersion] },
            new KeyVersion { Key = freeKeep, VersionId = AbsentVersion },
            new KeyVersion { Key = lockedPlain });
        var errors = (resp.DeleteErrors ?? []).Select(e => (e.Key, e.VersionId, e.Code, e.Message)).ToList();
        var deleted = resp.DeletedObjects ?? [];

        var deniedMessage = S3PolicyConditionProbes.DenialMessage(ctx, "s3:DeleteObjectVersion", $"{bucket}/{lockedVersion}");
        Ensure(errors.Count == 2, $"exactly the two refused entries must be in Errors, got {Py.Repr(errors)}");
        Ensure(
            errors.ToHashSet().SetEquals(
            [
                (lockedVersion, vid[lockedVersion], "AccessDenied", deniedMessage),
                (freeKeep, AbsentVersion, "NoSuchVersion", "The specified version does not exist."),
            ]),
            $"each refusal must sit at its own Key and VersionId with its own code and message, got {Py.Repr(errors)}");

        Ensure(deleted.Count == 2, $"exactly the two accepted entries must be in Deleted, got {S3VersionedBatchDeletes.DeletedRepr(resp)}");
        var byKey = deleted.ToDictionary(d => d.Key, S3VersionedBatchDeletes.AsDict, StringComparer.Ordinal);
        var dropped = byKey.GetValueOrDefault(freeDrop);
        Ensure(
            Py.Equal(dropped, new Dictionary<string, object?> { ["Key"] = freeDrop, ["VersionId"] = vid[freeDrop] }),
            $"the version delete must echo its Key and VersionId and stack no marker, got {Py.Repr(dropped)}");
        var marker = byKey.GetValueOrDefault(lockedPlain) ?? [];
        Ensure(
            marker.GetValueOrDefault("DeleteMarker") is true && !marker.ContainsKey("VersionId"),
            $"the delete without a version id must report a new delete marker, got {Py.Repr(marker)}");
        var markerVid = marker.GetValueOrDefault("DeleteMarkerVersionId") as string;
        Ensure(
            S3VersionedBatchDeletes.FullMatch(VersionId, markerVid) && !vid.ContainsValue(markerVid!),
            $"the delete marker must carry a fresh version id token distinct from every object version, got {Py.Repr(markerVid)}");

        var held = await Versions(s3, bucket);
        HashSet<(string Kind, string Key, string? VersionId)> expected =
        [
            ("object", freeKeep, vid[freeKeep]),
            ("object", lockedVersion, vid[lockedVersion]),
            ("object", lockedPlain, vid[lockedPlain]),
            ("marker", lockedPlain, markerVid),
            ("object", warmUp, vid[warmUp]),
        ];
        Ensure(
            held.SetEquals(expected),
            $"only the accepted entries may change the bucket: missing {Py.Repr(expected.Except(held).Order().ToList())}, " +
            $"unexpected {Py.Repr(held.Except(expected).Order().ToList())}");

        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        DeleteObjectsResponse? again = null;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            again = await S3Fidelity.DeleteObjectsAnswer(s3, bucket, new KeyVersion { Key = lockedVersion, VersionId = vid[lockedVersion] });
            if (S3VersionedBatchDeletes.NoErrors(again))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
        }

        Ensure(
            S3VersionedBatchDeletes.NoErrors(again!)
                && Py.Equal(
                    (again!.DeletedObjects ?? []).Select(S3VersionedBatchDeletes.AsDict).ToList(),
                    new[] { new Dictionary<string, object?> { ["Key"] = lockedVersion, ["VersionId"] = vid[lockedVersion] } }),
            "with the deny removed the same version delete must succeed, got " +
            $"Deleted {S3VersionedBatchDeletes.DeletedRepr(again!)}, Errors {S3Fidelity.DeleteErrorsRepr(again!)}");
        var left = (await Versions(s3, bucket)).Where(v => v.Key == lockedVersion).ToList();
        Ensure(left.Count == 0, $"the version deleted after the restore must be gone, still held: {Py.Repr(left)}");
    }
}
