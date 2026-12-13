namespace FactoryLab.E2ETests.Infrastructure;

/// <summary>A test that needs a running stack: skipped, not failed, when FACTORYLAB_E2E_WEB_URL is not set.</summary>
public sealed class E2EFactAttribute : FactAttribute
{
    public E2EFactAttribute()
    {
        if (E2ESettings.WebUrl is null)
            Skip = "Set FACTORYLAB_E2E_WEB_URL to the Web host of a running stack (see docs/testing.md).";
    }
}
