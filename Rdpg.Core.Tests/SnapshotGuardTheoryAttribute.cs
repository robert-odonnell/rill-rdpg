using System.Runtime.CompilerServices;
using Xunit;

namespace Rdpg.Core.Tests;

[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class SnapshotGuardTheoryAttribute : TheoryAttribute
{
    public SnapshotGuardTheoryAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (SnapshotTestMode.ShouldSkipRegularTests())
        {
            Skip = $"Skipped while {SnapshotTestMode.UpdateEnvVar}=1 (snapshot update mode).";
        }
    }
}
