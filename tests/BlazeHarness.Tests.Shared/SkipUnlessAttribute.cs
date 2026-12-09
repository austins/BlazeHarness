using System.Reflection;
using TUnit.Core;

namespace BlazeHarness.Tests.Shared;

/// <summary>Skips a test unless a static <see cref="bool"/> member is <see langword="true"/>.</summary>
/// <remarks>The member is probed once per test run by the type that declares it, so a slow capability probe stays cheap.</remarks>
/// <param name="reason">Why the test is skipped.</param>
/// <param name="member">The name of the static bool property or field.</param>
/// <param name="declaringType">The type that declares the member, or null for the test class.</param>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class SkipUnlessAttribute(string reason, string member, Type? declaringType = null)
    : SkipAttribute(reason)
{
    /// <summary>Gets the name of the static bool property or field.</summary>
    public string Member { get; } = member;

    /// <summary>Gets the type that declares the member, or null for the test class.</summary>
    public Type? DeclaringType { get; } = declaringType;

    /// <inheritdoc />
    public override Task<bool> ShouldSkip(TestRegisteredContext context)
    {
        return Task.FromResult(!SkipCondition.Read(DeclaringType ?? context.TestContext.Metadata.TestDetails.ClassType, Member));
    }
}

/// <summary>Skips a test when a static <see cref="bool"/> member is <see langword="true"/>.</summary>
/// <param name="reason">Why the test is skipped.</param>
/// <param name="member">The name of the static bool property or field.</param>
/// <param name="declaringType">The type that declares the member, or null for the test class.</param>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class SkipWhenAttribute(string reason, string member, Type? declaringType = null)
    : SkipAttribute(reason)
{
    /// <summary>Gets the name of the static bool property or field.</summary>
    public string Member { get; } = member;

    /// <summary>Gets the type that declares the member, or null for the test class.</summary>
    public Type? DeclaringType { get; } = declaringType;

    /// <inheritdoc />
    public override Task<bool> ShouldSkip(TestRegisteredContext context)
    {
        return Task.FromResult(SkipCondition.Read(DeclaringType ?? context.TestContext.Metadata.TestDetails.ClassType, Member));
    }
}

internal static class SkipCondition
{
#pragma warning disable S3011 // Probes are often private or internal statics; reading them is the point.
    private const BindingFlags Flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;
#pragma warning restore S3011

    public static bool Read(Type type, string member)
    {
        var value = type.GetProperty(member, Flags)?.GetValue(null) ?? type.GetField(member, Flags)?.GetValue(null);
        return value is bool b
            ? b
            : throw new InvalidOperationException($"{type.FullName}.{member} is not a static bool property or field.");
    }
}
