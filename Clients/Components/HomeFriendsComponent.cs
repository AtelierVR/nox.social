using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nox.CCK.Language;
using Nox.CCK.Mods.Events;
using Nox.CCK.Network;
using Nox.CCK.Utils;
using Nox.UI;
using Nox.Users;
using UnityEngine;
using UnityEngine.UI;
using Logger = Nox.CCK.Utils.Logger;

namespace Nox.Social.Clients.Components {
	public class HomeFriendsComponent : MonoBehaviour {
		private int _menuId;
		private RectTransform _listContent;
		private RectTransform _after;
		private GameObject _status;
		private TextLanguage _statusText;
		private TextLanguage _filterText;

		private GameObject _listAsset;
		private GameObject _cycleAsset;
		private GameObject _toggleAsset;
		private GameObject _playerAsset;

		private FriendsSnapshot _snapshot;
		private string _group = "all";
		private bool _onlineOnly;
		private bool _favoritesOnly;
		private bool _sortByName;
		private bool _loading;
		private int _rebuildVersion;
		private readonly List<GameObject> _rows = new();

		private EventSubscription _changed;
		private EventSubscription _relation;
		private CancellationTokenSource _cts;
		private CancellationToken _token;

		public static HomeFriendsComponent Attach(IMenu menu, GameObject root, CancellationToken cancellationToken = default) {
			var component = root.GetOrAddComponent<HomeFriendsComponent>();
			if (!component)
				return null;

			component.Cancel();
			component._menuId = menu.Id;
			component._cts    = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			component._token  = component._cts.Token;
			component.Build(root, component._token).Forget();
			return component;
		}

		private async UniTask Build(GameObject root, CancellationToken token) {
			try {
				await BuildInternal(root, token);
			} catch (OperationCanceledException) {
				// ignored
			}
		}

		private async UniTask BuildInternal(GameObject root, CancellationToken token) {
			var content = Reference.GetComponent<RectTransform>("content", root);
			var header  = Reference.GetReference("header", root);
			var after   = Reference.GetComponent<RectTransform>("after", header);

			var scrollAsset = await Client.GetAssetAsync<GameObject>("ui:prefabs/scroll.prefab", token);
			var infoAsset   = await Client.GetAssetAsync<GameObject>("ui:prefabs/infobox.prefab", token);

			_listAsset   = await Client.GetAssetAsync<GameObject>("ui:prefabs/list.prefab", token);
			_cycleAsset  = await Client.GetAssetAsync<GameObject>("ui:prefabs/header_button_modes.prefab", token);
			_toggleAsset = await Client.GetAssetAsync<GameObject>("settings:prefabs/toggle.prefab", token);
			_playerAsset = await Client.GetAssetAsync<GameObject>("players:player.prefab", token);

			token.ThrowIfCancellationRequested();

			if (!content || !after)
				return;

			_after = after;

			_status = infoAsset.Instantiate(content);
			_statusText = Reference.GetComponent<TextLanguage>("text", _status);
			_status.SetActive(false);

			var filter = _cycleAsset.Instantiate(after);
			filter.name = "[home_friends_filter]";
			var filterMode = ActivateMode(filter, "text_only");
			_filterText = filterMode ? filterMode.GetComponentInChildren<TextLanguage>(true) : null;
			Reference.GetComponent<Button>("button", filter)
				.onClick.AddListener(CycleGroup);

			var settings = _cycleAsset.Instantiate(after);
			settings.name = "[home_friends_settings]";
			var settingsMode = ActivateMode(settings, "image_only");
			var settingsIcon = settingsMode ? settingsMode.GetComponentInChildren<Image>(true) : null;
			if (settingsIcon)
				settingsIcon.sprite = await Client.GetAssetAsync<Sprite>("ui:icons/settings.png", token);
			Reference.GetComponent<Button>("button", settings)
				.onClick.AddListener(OpenSettings);

			UpdateFilterText();

			var scroll = scrollAsset.Instantiate(content);
			var list   = _listAsset.Instantiate(Reference.GetComponent<RectTransform>("content", scroll));
			_listContent = Reference.GetComponent<RectTransform>("content", list);

			UpdateLayout.UpdateImmediate(after);
			UpdateLayout.UpdateImmediate(content);

			var events = Client.API?.EventAPI;
			if (events != null) {
				_changed  = events.Subscribe("user_changed", OnUserChanged);
				_relation = events.Subscribe("user_relation_changed", OnRelationChanged);
			}

			Load().Forget();
		}

		private static RectTransform ActivateMode(GameObject button, string mode) {
			RectTransform active = null;

			for (var i = 0; i < button.transform.childCount; i++) {
				var child = button.transform.GetChild(i);
				if (!child.name.StartsWith("image_") && child.name != "text_only")
					continue;

				var on = child.name == mode;
				child.gameObject.SetActive(on);
				if (on)
					active = child as RectTransform;
			}

			return active;
		}

		private void OnDestroy() {
			var events = Client.API?.EventAPI;
			if (events != null) {
				if (_changed != null) events.Unsubscribe(_changed);
				if (_relation != null) events.Unsubscribe(_relation);
			}

			_changed  = null;
			_relation = null;
			Cancel();
		}

		public void Cancel() {
			try {
				_cts?.Cancel();
			} catch (ObjectDisposedException) {
				// ignored
			}

			_cts?.Dispose();
			_cts   = null;
			_token = CancellationToken.None;

			foreach (var row in _rows)
				if (row)
					row.Destroy();
			_rows.Clear();
		}

		private async UniTaskVoid Load(bool force = false) {
			if (_loading)
				return;

			_loading = true;

			if (_snapshot == null)
				SetStatus("friends.loading");

			try {
				var snapshot = await FriendsCache.Get(
					force,
					partial => {
						if (_token.IsCancellationRequested)
							return;

						_snapshot = partial;
						UpdateFilterText();
						Rebuild().Forget();
					}
				);

				if (_token.IsCancellationRequested)
					return;

				if (snapshot == null) {
					SetStatus("friends.error");
					return;
				}

				_snapshot = snapshot;
			} catch (Exception e) {
				Logger.LogError(e);
				SetStatus("friends.error");
			} finally {
				_loading = false;
			}

			if (_token.IsCancellationRequested)
				return;

			UpdateFilterText();
			await Rebuild();
		}

		private void OnUserChanged(EventData context) {
			if (!context.TryGet(0, out IUser user) || user == null || _snapshot?.Users == null)
				return;

			var changed = false;
			for (var i = 0; i < _snapshot.Users.Length; i++) {
				if (_snapshot.Users[i] == null || !_snapshot.Users[i].Identifier.Equals(user.Identifier))
					continue;
				_snapshot.Users[i] = user;
				changed = true;
			}

			if (changed)
				Rebuild().Forget();
		}

		private void OnRelationChanged(EventData context) {
			FriendsCache.Invalidate();
			Load(true).Forget();
		}

		private IReadOnlyList<IFavorites> Favorites
			=> _snapshot?.Groups ?? Array.Empty<IFavorites>();

		private void UpdateFilterText() {
			if (!_filterText)
				return;

			UpdateFilterLabel();

			if (_after)
				UpdateLayout.UpdateImmediate(_after);
		}

		private void UpdateFilterLabel() {
			if (_group == "all") {
				_filterText.UpdateText("friends.filter.all");
				return;
			}

			var keys  = GetGroupKeys();
			var index = Array.IndexOf(keys, _group);

			if (index <= 0) {
				_group = "all";
				_filterText.UpdateText("friends.filter.all");
				return;
			}

			_filterText.UpdateText("friends.group.favorite", new[] { index.ToString() });
		}

		private string[] GetGroupKeys() {
			var keys = new List<string> { "all" };
			foreach (var group in Favorites) {
				if (!string.IsNullOrEmpty(group.Key) && !keys.Contains(group.Key))
					keys.Add(group.Key);
			}
			return keys.ToArray();
		}

		private void CycleGroup() {
			var keys  = GetGroupKeys();
			var index = Array.IndexOf(keys, _group);
			_group = keys[(index + 1) % keys.Length];
			UpdateFilterText();
			Rebuild().Forget();
		}

		private List<IUser> FilterUsers() {
			IEnumerable<IUser> users = _snapshot?.Users ?? Array.Empty<IUser>();

			if (_group != "all") {
				var group = Favorites.FirstOrDefault(g => g.Key == _group);
				if (group?.Values != null)
					users = users.Where(u => group.Values.Contains(u.Identifier));
			}

			if (_favoritesOnly)
				users = users.Where(u => Favorites.Any(g => g.Values != null && g.Values.Contains(u.Identifier)));

			if (_onlineOnly)
				users = users.Where(IsOnline);

			if (_sortByName)
				users = users.OrderBy(u => u?.Display ?? u?.Username ?? string.Empty, StringComparer.OrdinalIgnoreCase);

			return users.Where(u => u != null).ToList();
		}

		private static bool IsOnline(IUser user) {
			var status = user?.Presence?.Status ?? UserStatus.OFFLINE;
			return status != UserStatus.OFFLINE && status != UserStatus.NONE;
		}

		private async UniTask Rebuild() {
			var version = ++_rebuildVersion;
			var token   = _token;

			foreach (var row in _rows)
				if (row)
					row.Destroy();
			_rows.Clear();

			if (!_listContent || token.IsCancellationRequested)
				return;

			if (_snapshot == null) {
				SetStatus("friends.loading");
				return;
			}

			var users = FilterUsers();
			if (users.Count == 0) {
				SetStatus("friends.filter.empty");
				return;
			}

			ClearStatus();

			if (!_playerAsset) {
				SetStatus("friends.error");
				return;
			}

			try {
				foreach (var user in users) {
					var row = await CreateRow(user, token);

					if (token.IsCancellationRequested || version != _rebuildVersion) {
						if (row)
							row.Destroy();
						return;
					}

					_rows.Add(row);
				}
			} catch (OperationCanceledException) {
				return;
			}

			UpdateLayout.UpdateImmediate(_listContent);
		}

		private async UniTask<GameObject> CreateRow(IUser user, CancellationToken token) {
			var row = await _playerAsset.InstantiateAsync(_listContent, cancellationToken: token);
			var current = user;

			row.name = $"[home_friend_{user.Username ?? user.Id.ToString()}]";

			Reference.GetComponent<TextLanguage>("text", row)
				.UpdateText("value", new[] { user.Display ?? user.Username ?? user.Identifier.ToString() });

			var banner = Reference.GetComponent<Image>("image", row);
			if (banner) {
				if (string.IsNullOrEmpty(user.Banner))
					banner.sprite = null;
				else
					banner.GetOrAddComponent<NetworkImage>().Url = user.Banner;
			}

			var thumbnail          = Reference.GetComponent<Image>("thumbnail", row);
			var thumbnailContainer = Reference.GetComponent<RectTransform>("thumbnail_container", row);
			if (thumbnail) {
				if (string.IsNullOrEmpty(user.Thumbnail)) {
					thumbnail.sprite = null;
					if (thumbnailContainer)
						thumbnailContainer.gameObject.SetActive(false);
				} else {
					thumbnail.GetOrAddComponent<NetworkImage>().Url = user.Thumbnail;
					if (thumbnailContainer)
						thumbnailContainer.gameObject.SetActive(true);
				}
			}

			Reference.GetComponent<Button>("button", row)
				.onClick.AddListener(() => Client.UiAPI?.Navigate(_menuId, "users", ("user", current)));

			return row;
		}

		private void SetStatus(string key, string[] args = null) {
			if (!_status)
				return;

			_statusText.UpdateText(key, args);
			_status.SetActive(true);
			UpdateLayout.UpdateImmediate(_status);
		}

		private void ClearStatus() {
			if (_status)
				_status.SetActive(false);
		}

		private void OpenSettings() {
			var menu = Client.UiAPI?.Get<IMenu>(_menuId);
			if (menu == null)
				return;

			var builder = Client.UiAPI.MakeModal(menu);
			if (builder == null)
				return;

			builder.SetTitle("friends.filter.title");
			builder.SetClosable(true);
			builder.SetOptions(OnFilterChanged, GetFilterOptions(), _toggleAsset, IsFilterOn);
			builder.SetContent("empty");

			var modal = builder.Build();
			modal.OnClose.AddListener(() => modal.Dispose());
			modal.Show();
		}

		private static Dictionary<string, string[]> GetFilterOptions()
			=> new() {
				["online"]    = new[] { "friends.filter.online" },
				["favorites"] = new[] { "friends.filter.favorites" },
				["sort_name"] = new[] { "friends.filter.sort_name" }
			};

		private bool IsFilterOn(string key)
			=> key switch {
				"online"    => _onlineOnly,
				"favorites" => _favoritesOnly,
				"sort_name" => _sortByName,
				_           => false
			};

		private void OnFilterChanged(string key) {
			switch (key) {
				case "online":
					_onlineOnly = !_onlineOnly;
					break;
				case "favorites":
					_favoritesOnly = !_favoritesOnly;
					break;
				case "sort_name":
					_sortByName = !_sortByName;
					break;
				default:
					return;
			}

			Rebuild().Forget();
		}
	}
}
