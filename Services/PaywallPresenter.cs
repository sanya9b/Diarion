using System;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Services.Store;
using Diarion.ViewModels;
using Diarion.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;

namespace Diarion.Services;

/// <summary>
/// Shows the paywall when anything asks for it (spec 15, R4.2, R5.2): a blocked write, "Renew",
/// "Subscribe" in Settings, the end of onboarding. One sheet at a time, modal over whatever is on
/// screen, and only where a store exists to pay through.
/// </summary>
public sealed class PaywallPresenter : IRecipient<PaywallRequestedMessage>
{
    private readonly IServiceProvider _services;
    private readonly IEntitlementService _entitlements;
    private readonly IStoreClient _store;
    private bool _showing;

    public PaywallPresenter(IServiceProvider services, IEntitlementService entitlements, IStoreClient store)
    {
        _services = services;
        _entitlements = entitlements;
        _store = store;
    }

    private bool _started;

    /// <summary>
    /// Idempotent: on Android the activity can be finished (back on the root page) and created again
    /// while the process and this singleton live on, so <c>App.CreateWindow</c> runs twice and a
    /// second Register would throw "already subscribed" — which it did, on the emulator, 2026-11-05.
    /// </summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        WeakReferenceMessenger.Default.Register(this);
    }

    public void Receive(PaywallRequestedMessage message) =>
        MainThread.BeginInvokeOnMainThread(() => _ = ShowAsync(message.Reason));

    private async Task ShowAsync(PaywallReason reason)
    {
        if (_showing || !_store.IsAvailable) return;

        // A blocked write or the post-onboarding prompt mean nothing to someone who may write; a
        // tap on "Support with a subscription" does. A request for Plus means something to anyone
        // who has no Plus, writing or not (spec 22, D14).
        var offer = reason == PaywallReason.PlusNeeded ? PaywallOffer.Plus : PaywallOffer.Base;
        var state = _entitlements.Current;
        if (offer == PaywallOffer.Plus ? state.Tier == AccessTier.Plus
            : reason != PaywallReason.UserRequested && state.CanWrite)
        {
            return;
        }

        var navigation = Application.Current?.Windows.FirstOrDefault()?.Page?.Navigation;
        if (navigation is null) return;

        var page = _services.GetRequiredService<PaywallPage>();
        page.ViewModel.Offer = offer;
        _showing = true;
        page.ViewModel.Closed = () => MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                if (navigation.ModalStack.Contains(page))
                    await navigation.PopModalAsync();
            }
            finally
            {
                _showing = false;

                // The marks of what only Plus opens are read again (spec 22, D14).
                WeakReferenceMessenger.Default.Send(new PaywallClosedMessage());
            }
        });

        try
        {
            await navigation.PushModalAsync(page);
        }
        catch
        {
            _showing = false;
            throw;
        }
    }
}
