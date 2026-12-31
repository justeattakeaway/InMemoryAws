// Translated from behavioral/iam/check_user_with_path.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.user-with-path</summary>
[Category("AwsEvaluationSuite")]
public sealed class UserWithPath
{
    /// <summary>
    /// CreateUser with Path includes path in ARN and GetUser response.
    /// </summary>
    [Test]
    [DisplayName("iam.user-with-path")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var name = FidelityContext.UniqueName("sim2real-behav-user-");
        var path = "/sim2real/testing/";
        await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Path = path });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }));
        var user = (await iam.GetUserAsync(new GetUserRequest { UserName = name })).User;
        Ensure(user.Path == path, $"GetUser must echo the Path, got {Py.Repr(user.Path)}");
        var expectedArn = $"arn:aws:iam::{account}:user{path}{name}";
        Ensure(user.Arn == expectedArn, $"user ARN must compose path and name exactly: {Py.Repr(user.Arn)} != {Py.Repr(expectedArn)}");
    }
}
