using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nox.CCK.Language;
using Nox.CCK.Mods.Cores;
using Nox.CCK.Mods.Events;
using Nox.CCK.Mods.Initializers;
using Nox.Network;
using Nox.Social.Clients.Pages;
using Nox.UI;
using Nox.Users;
using Nox.Tables;

namespace Nox.Social.Clients {
	public class Client : IClientModInitializer {
		static internal Client Instance { get; private set; }
		static internal IClientModCoreAPI API { get; private set; }

		static internal IUiAPI UiAPI
			=> API?.ModAPI
				?.GetMod("ui")
				?.GetInstance<IUiAPI>();

		static internal IUserAPI UserAPI
			=> API?.ModAPI
				?.GetMod("users")
				?.GetInstance<IUserAPI>();

		static internal INetworkAPI NetworkAPI
			=> API?.ModAPI
				?.GetMod("network")
				?.GetInstance<INetworkAPI>();

		static internal ITableAPI TableAPI
			=> API?.ModAPI
				?.GetMod("tables")
				?.GetInstance<ITableAPI>();

		public static T GetAsset<T>(string path) where T : UnityEngine.Object
			=> API?.AssetAPI?.GetAsset<T>(path);

		public static UniTask<T> GetAssetAsync<T>(string path, CancellationToken cancellationToken = default) where T : UnityEngine.Object
			=> API?.AssetAPI?.GetAssetAsync<T>(path, cancellationToken) ?? UniTask.FromResult<T>(null);

		private EventSubscription[] _events = Array.Empty<EventSubscription>();
		private LanguagePack       _language;

		public void OnInitializeClient(IClientModCoreAPI api) {
			Instance = this;
			API      = api;
			_language = api.AssetAPI.GetAsset<LanguagePack>("lang.asset");
			LanguageManager.AddPack(_language);
			_events = System.Array.Empty<EventSubscription>();
		}

		public void OnDisposeClient() {
			foreach (var e in _events)
				API?.EventAPI?.Unsubscribe(e);
			LanguageManager.RemovePack(_language);
			_events   = Array.Empty<EventSubscription>();
			_language = null;
			API       = null;
			Instance  = null;
		}

	}
}
