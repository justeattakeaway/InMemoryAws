// Translated from behavioral/iam/check_create_get_instance_profile.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.create-get-instance-profile</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateGetInstanceProfile
{
    private const string Check = "create-get-instance-profile";

    /// <summary>
    /// CreateInstanceProfile -&gt; GetInstanceProfile returns consistent data.
    /// </summary>
    [Test]
    [DisplayName("iam.create-get-instance-profile")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-ip-");
        var created = (await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest
        {
            InstanceProfileName = name,
            Path = "/",
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).InstanceProfile;
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = name }));
        var resp = await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = name });
        var ip = resp.InstanceProfile;
        Ensure(ip.InstanceProfileName == name, $"expected InstanceProfileName {Py.Repr(name)}, got {Py.Repr(ip.InstanceProfileName)}");
        Ensure(ip.Path == "/", $"expected Path '/', got {Py.Repr(ip.Path)}");
        Ensure(ip.Arn == created.Arn, $"GetInstanceProfile Arn {Py.Repr(ip.Arn)} != CreateInstanceProfile Arn {Py.Repr(created.Arn)}");
        Ensure(
            ip.InstanceProfileId == created.InstanceProfileId,
            $"GetInstanceProfile InstanceProfileId {Py.Repr(ip.InstanceProfileId)} != CreateInstanceProfile InstanceProfileId {Py.Repr(created.InstanceProfileId)}");
        Ensure(Py.Equal((ip.Roles ?? []), Array.Empty<object>()), $"expected no roles on a freshly created profile, got {Py.Repr((ip.Roles ?? []))}");
    }
}
