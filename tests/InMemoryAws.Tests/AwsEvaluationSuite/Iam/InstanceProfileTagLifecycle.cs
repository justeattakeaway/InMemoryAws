// Translated from behavioral/iam/check_instance_profile_tag_lifecycle.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.instance-profile-tag-lifecycle</summary>
[Category("AwsEvaluationSuite")]
public sealed class InstanceProfileTagLifecycle
{
    /// <summary>
    /// Instance-profile tags list back after TagInstanceProfile; untag removes only the named key. After
    /// deletion, GetInstanceProfile and TagInstanceProfile both fail NoSuchEntity with AWS's exact message.
    /// </summary>
    [Test]
    [DisplayName("iam.instance-profile-tag-lifecycle")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-instprof-");

        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = name });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = name }),
            "NoSuchEntity"));

        await RetryUntilSuccess(() => iam.TagInstanceProfileAsync(new TagInstanceProfileRequest
        {
            InstanceProfileName = name,
            Tags = [new Tag { Key = "Environment", Value = "sim2real-test" }, new Tag { Key = "Owner", Value = "behavioral-suite" }],
        }));

        var tagsMap = Tagmap(
            ((await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest { InstanceProfileName = name })).Tags ?? []));
        Ensure(tagsMap.GetValueOrDefault("Environment") == "sim2real-test", $"expected Environment=sim2real-test, got {Py.Repr(tagsMap)}");
        Ensure(tagsMap.GetValueOrDefault("Owner") == "behavioral-suite", $"expected Owner=behavioral-suite, got {Py.Repr(tagsMap)}");

        await iam.UntagInstanceProfileAsync(new UntagInstanceProfileRequest { InstanceProfileName = name, TagKeys = ["Environment"] });

        var tagsAfter = Tagmap(
            ((await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest { InstanceProfileName = name })).Tags ?? []));
        Ensure(!tagsAfter.ContainsKey("Environment"), $"targeted key survived untag: {Py.Repr(tagsAfter)}");
        Ensure(tagsAfter.GetValueOrDefault("Owner") == "behavioral-suite", $"untouched key lost after untag: {Py.Repr(tagsAfter)}");

        await iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = name });
        var (code, message) = await Error(() => iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = name }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity reading a deleted instance profile, got {code}");
        var expectedRead = $"Instance Profile {name} cannot be found.";
        Ensure(
            message == expectedRead,
            $"GetInstanceProfile on the deleted profile must carry AWS's exact message {Py.Repr(expectedRead)}; got {Py.Repr(message)}");
        var (mutateCode, mutateMessage) = await Error(() => iam.TagInstanceProfileAsync(new TagInstanceProfileRequest
        {
            InstanceProfileName = name,
            Tags = [new Tag { Key = "k", Value = "v" }],
        }));
        Ensure(mutateCode == "NoSuchEntity", $"expected NoSuchEntity tagging a deleted instance profile, got {mutateCode}");
        var expectedMutate = $"Instance Profile {name} cannot be found.";
        Ensure(
            mutateMessage == expectedMutate,
            $"TagInstanceProfile on the deleted profile must carry AWS's exact message {Py.Repr(expectedMutate)}; got {Py.Repr(mutateMessage)}");
    }

    private static Dictionary<string, string> Tagmap(List<Tag> tags)
    {
        return tags.ToDictionary(t => t.Key, t => t.Value);
    }

    /// <summary>
    /// `(code, message)` of a call real AWS refuses; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS refuses this call, but it succeeded and returned {Py.Repr(result)}");

    private static async Task<T> RetryUntilSuccess<T>(Func<Task<T>> fn, double timeoutS = 15.0, double intervalS = 1.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code != "NoSuchEntityException" || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }
    }
}
