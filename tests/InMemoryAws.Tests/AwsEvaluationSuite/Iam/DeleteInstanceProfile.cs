// Translated from behavioral/iam/check_delete_instance_profile.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-instance-profile</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteInstanceProfile
{
    private const string ErrNoSuchEntity = "NoSuchEntity";

    /// <summary>
    /// DeleteInstanceProfile removes it; the id reads gone, rejects a mutation, and is reusable.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-instance-profile")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-ip-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = name, Path = "/" });
        var live = true;
        ctx.OnCleanup(async () =>
        {
            if (live)
            {
                await iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = name });
            }
        });

        await iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = name });
        live = false;

        var (code, message) = await ErrorCode(() => iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = name }));
        Ensure(code == ErrNoSuchEntity, $"expected {ErrNoSuchEntity} on get after delete, got {Py.Repr(code)}");
        Ensure(
            message == $"Instance Profile {name} cannot be found.",
            $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(message)}");

        var (mutateCode, mutateMessage) = await ErrorCode(() => iam.TagInstanceProfileAsync(new TagInstanceProfileRequest
        {
            InstanceProfileName = name,
            Tags = [new Tag { Key = "sim2real-behav-probe", Value = "post-delete" }],
        }));
        Ensure(mutateCode == ErrNoSuchEntity, $"expected {ErrNoSuchEntity} tagging a deleted profile, got {Py.Repr(mutateCode)}");
        Ensure(
            mutateMessage == $"Instance Profile {name} cannot be found.",
            $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(mutateMessage)}");

        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = name, Path = "/" });
        live = true;
        List<string> profiles = (await Listed(iam)).Select(p => p.InstanceProfileName).ToList();
        Ensure(profiles.Contains(name), "freed instance profile name did not become reusable");
    }

    private static Task<(string Code, string Message)> ErrorCode(Func<Task> fn) =>
        IamFidelity.Error(fn, "expected a ClientError, call succeeded");

    /// <summary>
    /// Every item an IAM listing returns, across all pages.
    /// </summary>
    private static async Task<List<InstanceProfile>> Listed(AmazonIdentityManagementServiceClient iam)
    {
        var found = new List<InstanceProfile>();
        await foreach (var page in iam.Paginators.ListInstanceProfiles(new ListInstanceProfilesRequest()).Responses)
        {
            foreach (var item in (page.InstanceProfiles ?? []))
            {
                found.Add(item);
            }
        }

        return found;
    }
}
