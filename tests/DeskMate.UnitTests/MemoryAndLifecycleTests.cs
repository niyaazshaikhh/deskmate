using System.Runtime.CompilerServices;
using DeskMate.Application;
using DeskMate.Application.Session;
using DeskMate.Domain;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class MemoryAndLifecycleTests
{
    [Fact]
    public void MockUiStateStore_AndCoordinator_SubscribersAreCollectible_AfterUnsubscribe()
    {
        var store = new MockUiStateStore();
        var (weakSubscriber, weakCoordinator) = CreateAndDetachSubscriber(store);

        ForceGcPass();

        Assert.False(weakSubscriber.IsAlive);
        Assert.False(weakCoordinator.IsAlive);
        Assert.NotNull(store.Settings);
    }

    [Fact]
    public void MockUiStateStore_RetainsLiveSubscriberUntilUnsubscribed()
    {
        var store = new MockUiStateStore();
        var weakRef = CreateAttachedSubscriberWithoutLocalRoot(store);

        ForceGcPass();
        // Store event holds a strong reference while attached; no local variable keeps it alive.
        Assert.True(weakRef.IsAlive);

        DetachWeakSubscriber(weakRef);

        ForceGcPass();
        Assert.False(weakRef.IsAlive);
        Assert.NotNull(store.Settings);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DetachWeakSubscriber(WeakReference weakRef)
    {
        if (weakRef.Target is TestSubscriber target)
        {
            target.Detach();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateAttachedSubscriberWithoutLocalRoot(MockUiStateStore store) =>
        new(new TestSubscriber(store));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Subscriber, WeakReference Coordinator) CreateAndDetachSubscriber(MockUiStateStore store)
    {
        var subscriber = new TestSubscriber(store);
        var unboundCoordinator = new MockSessionCoordinator();
        MockSessionCoordinator.NotifyProviderCredentialSaved("example-a");

        subscriber.Detach();
        return (new WeakReference(subscriber), new WeakReference(unboundCoordinator));
    }

    private static void ForceGcPass()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    private sealed class TestSubscriber
    {
        private MockUiStateStore? _store;

        public TestSubscriber(MockUiStateStore store)
        {
            _store = store;
            _store.SettingsChanged += OnSettingsChanged;
            _store.CredentialsChanged += OnCredentialsChanged;
            _store.SelectedHistorySessionChanged += OnSelectedHistoryChanged;
        }

        public void Detach()
        {
            if (_store is null)
            {
                return;
            }

            _store.SettingsChanged -= OnSettingsChanged;
            _store.CredentialsChanged -= OnCredentialsChanged;
            _store.SelectedHistorySessionChanged -= OnSelectedHistoryChanged;
            _store = null;
        }

        private void OnSettingsChanged(AppSettings _) { }
        private void OnCredentialsChanged() { }
        private void OnSelectedHistoryChanged(string? _) { }
    }
}
