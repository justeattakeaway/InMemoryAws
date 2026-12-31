// Translated from behavioral/iam/check_user_arn_format.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.user-arn-format</summary>
[Category("AwsEvaluationSuite")]
public sealed class UserArnFormat
{
    /// <summary>
    /// User ARN follows arn:aws:iam::&lt;account&gt;:user/&lt;path&gt;&lt;name&gt;.
    /// </summary>
    [Test]
    [DisplayName("iam.user-arn-format")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var name = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }));
        var user = (await iam.GetUserAsync(new GetUserRequest { UserName = name })).User;
        var arn = user.Arn;
        var expected = $"arn:aws:iam::{account}:user/{name}";
        Ensure(arn == expected, $"ARN {Py.Repr(arn)} does not equal {Py.Repr(expected)}");
        Ensure(arn.Split(":").ToList()[3] == "", $"IAM is global so the ARN region field must be empty, got {Py.Repr(arn)}");
    }
}
