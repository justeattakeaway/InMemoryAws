// Translated from behavioral/iam/check_tag_instance_profile_duplicate_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.tag-instance-profile-duplicate-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TagInstanceProfileDuplicateKeyRejected
{
    /// <summary>
    /// TagInstanceProfile rejects a call that supplies the exact same tag key twice and never partially
    /// applies it; two keys differing only by case are distinct tags and both are stored.
    /// </summary>
    [Test]
    [DisplayName("iam.tag-instance-profile-duplicate-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var profile = FidelityContext.UniqueName("sim2real-behav-tipd-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = profile });
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profile }));
        await iam.TagInstanceProfileAsync(new TagInstanceProfileRequest
        {
            InstanceProfileName = profile,
            Tags = [new Tag { Key = "Team", Value = "payments" }],
        });

        async Task<Dictionary<string, string>> Tags()
        {
            return ((await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest { InstanceProfileName = profile })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        }

        Ensure(Py.Equal(await Tags(), new Dictionary<string, string> { ["Team"] = "payments" }), $"unexpected initial tags {Py.Repr(await Tags())}");

        var (code, message) = await Error(() => iam.TagInstanceProfileAsync(new TagInstanceProfileRequest
        {
            InstanceProfileName = profile,
            Tags = [new Tag { Key = "Team", Value = "a" }, new Tag { Key = "Team", Value = "b" }],
        }));
        Ensure(code == "InvalidInput", $"expected InvalidInput for an exact duplicate key, got {Py.Repr(code)}: {Py.Repr(message)}");
        var expected = "Duplicate tag keys found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        Ensure(
            Py.Equal(await Tags(), new Dictionary<string, string> { ["Team"] = "payments" }),
            "a rejected TagInstanceProfile call must not mutate existing tags");

        await iam.TagInstanceProfileAsync(new TagInstanceProfileRequest
        {
            InstanceProfileName = profile,
            Tags = [new Tag { Key = "Region", Value = "x" }, new Tag { Key = "region", Value = "y" }],
        });
        Ensure(
            Py.Equal(await Tags(), new Dictionary<string, string> { ["Team"] = "payments", ["Region"] = "x", ["region"] = "y" }),
            $"keys differing only by case must be stored as distinct tags, got {Py.Repr(await Tags())}");
    }

    /// <summary>
    /// (Error.Code, Error.Message) of the ClientError fn() raises; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded: {Py.Repr(result)}");
}
