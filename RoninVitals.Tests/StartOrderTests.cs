using System.Reflection;
using System.Runtime.CompilerServices;
using RoninVitals.Services;
using Xunit;

namespace RoninVitals.Tests;

public class StartOrderTests
{
    /// <summary>
    /// The order of several module initializers is up to the compiler, and the signature check loads Windows libraries, which must
    /// only happen after they are limited to the system folder. So there is one, and it does both in that order.
    /// </summary>
    [Fact]
    public void TheAppHasOneStartRoutine() =>
        Assert.Single(typeof(ElevationService).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)),
            method => method.IsDefined(typeof(ModuleInitializerAttribute), inherit: false));
}
