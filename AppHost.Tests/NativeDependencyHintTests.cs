using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class NativeDependencyHintTests
{
    [Fact]
    public void Missing_webkit_library_is_detected()
    {
        var error = new DllNotFoundException("libwebkit2gtk-4.1.so.37: cannot open shared object file");
        Assert.True(NativeDependencyHint.IsWebKitError(error));
    }

    [Fact]
    public void Wrapped_photino_failure_is_detected()
    {
        var error = new TypeInitializationException("Photino.NET.PhotinoWindow",
            new ApplicationException("Could not load WebKit2GTK"));
        Assert.True(NativeDependencyHint.IsWebKitError(error));
    }

    [Fact]
    public void Unrelated_failure_is_not_mislabelled()
    {
        Assert.False(NativeDependencyHint.IsWebKitError(new InvalidOperationException("database locked")));
    }

    [Fact]
    public void Hint_covers_all_three_package_managers()
    {
        Assert.Contains("apt install libwebkit2gtk-4.1-0", NativeDependencyHint.Message);
        Assert.Contains("dnf install webkit2gtk4.1", NativeDependencyHint.Message);
        Assert.Contains("pacman -S webkit2gtk-4.1", NativeDependencyHint.Message);
        Assert.Contains("install.sh", NativeDependencyHint.Message);
    }
}
