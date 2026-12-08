using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Nox.CCK.Mods.Events;
using Nox.CCK.Utils;
using Nox.Social.Clients.Components;
using Nox.UI;
using Nox.Users;
using UnityEngine;
using Logger = Nox.CCK.Utils.Logger;

namespace Nox.Social.Clients.Pages {
	public class FriendsPage : IPage {
		public static string GetStaticKey()
			=> "friends";

		public string GetKey()
			=> GetStaticKey();

		private int _menuId;
		private object[] _context;
		private GameObject _content;
		private FriendsComponent _component;
		private bool _isLoading;
		private bool _loaded;

		public class Group {
			public string Key;
			public string Title;
			public string TitleKey;
			public string[] TitleArgs;
			public IUser[] Elements;
		}

		public Group[] Groups = Array.Empty<Group>();

		/// <summary>True while the friends list is being fetched.</summary>
		public bool IsLoading
			=> _isLoading;

		/// <summary>True when the last fetch failed.</summary>
		public bool HasError { get; private set; }

		public static IPage Create(IMenu menu, object[] context)
			=> new FriendsPage {
				_menuId = menu.Id,
				_context = context
			};

		public object[] GetContext()
			=> _context;

		public IMenu GetMenu()
			=> Client.UiAPI?.Get<IMenu>(_menuId);

		public GameObject GetContent(RectTransform parent) {
			if (_content)
				return _content;
			(_content, _component) = FriendsComponent.Create(this, parent);
			Listen();
			return _content;
		}

		private EventSubscription _changed;
		private EventSubscription _relation;
		private bool _refreshQueued;

		private void Listen() {
			if (_changed != null)
				return;

			var events = Client.API?.EventAPI;

			if (events == null)
				return;

			_changed = events.Subscribe("user_changed", OnUserChanged);
			_relation = events.Subscribe("user_relation_changed", OnRelationChanged);
		}

		private void OnUserChanged(EventData context) {
			if (!context.TryGet(0, out IUser user) || user == null)
				return;

			if (!ApplyUser(user))
				return;

			_component?.RefreshUser(user);
		}

		private void OnRelationChanged(EventData context) {
			if (!context.TryGet(0, out Identifier _))
				return;

			FriendsCache.Invalidate();
			QueueRefresh();
		}

		private void QueueRefresh() {
			if (_refreshQueued || !_loaded)
				return;

			_refreshQueued = true;
			QueueRefreshAsync().Forget();
		}

		private async UniTaskVoid QueueRefreshAsync() {
			await UniTask.Delay(300, ignoreTimeScale: true);

			_refreshQueued = false;

			if (_component != null)
				Refresh().Forget();
		}

		internal bool ApplyUser(IUser user) {
			var changed = false;

			foreach (var group in Groups)
				for (var i = 0; i < group.Elements.Length; i++) {
					if (group.Elements[i] == null || !group.Elements[i].Identifier.Equals(user.Identifier))
						continue;

					group.Elements[i] = user;
					changed = true;
				}

			return changed;
		}

		// The content is created (and shows a loading placeholder) right before OnOpen,
		// so the fetch is done once in OnDisplay instead of both OnOpen and OnDisplay.
		public void OnOpen(IPage lastPage) { }

		// Only fetch on the first display (or after a failure). Use the refresh button
		// (or OnRefresh) to force an update afterwards, avoiding a full reload on each visit.
		public void OnDisplay(IPage lastPage) {
			if (_loaded || _isLoading)
				return;
			Refresh().Forget();
		}

		public void OnRefresh()
			=> Refresh(true).Forget();

		public void OnRemove() {
			var events = Client.API?.EventAPI;

			if (events != null) {
				if (_changed != null) events.Unsubscribe(_changed);
				if (_relation != null) events.Unsubscribe(_relation);
			}

			_changed = null;
			_relation = null;
			_refreshQueued = false;
			_component = null;
			_content = null;
			_loaded = false;
			_isLoading = false;
		}

		private async UniTask Refresh(bool force = false) {
			if (_isLoading)
				return;
			_isLoading = true;
			HasError = false;

			// Show the loading indicator only on the first load to avoid flickering.
			if (!_loaded)
				_component?.SetStatus("friends.loading");

			try {
				var snapshot = await FriendsCache.Get(
					force,
					onProgress: partial => {
						Apply(partial);
						Render().Forget();
					}
				);

				if (snapshot == null) {
					HasError = true;
					return;
				}

				Apply(snapshot);
			} catch (Exception e) {
				Logger.LogError(e);
				HasError = true;
			} finally {
				_isLoading = false;
			}

			await Render();
		}

		private void Apply(FriendsSnapshot snapshot) {
			var users  = snapshot?.Users ?? Array.Empty<IUser>();
			var tables = snapshot?.Groups ?? Array.Empty<IFavorites>();
			var groups = new List<Group>();
			var claimed = new HashSet<Identifier>();

			foreach (var table in tables) {
				if (table?.Values == null)
					continue;

				var elements = users
					.Where(u => table.Values.Contains(u.Identifier))
					.ToArray();

				if (elements.Length == 0)
					continue;

				foreach (var element in elements)
					claimed.Add(element.Identifier);

				var group = new Group {
					Key      = table.Key,
					Title    = table.Label,
					Elements = elements
				};

				if (string.IsNullOrEmpty(group.Title)) {
					var key    = table.Key;
					var number = string.IsNullOrEmpty(key) ? null : key[(key.LastIndexOf('.') + 1)..];

					if (number == "0") {
						group.TitleKey = "friends.group.favorites";
					} else {
						group.TitleKey = "friends.group.favorite";
						group.TitleArgs = new[] { number };
					}
				}

				groups.Add(group);
			}

			// Users that are friends but not in favorites
			var others = users
				.Where(u => !claimed.Contains(u.Identifier))
				.ToArray();

			if (others.Length > 0)
				groups.Add(new Group { Key = "all", Title = null, TitleKey = "friends.others", Elements = others });

			Groups  = groups.ToArray();
			_loaded = true;
		}

		private async UniTask Render() {
			if (_component == null)
				return;

			// When groups are available the component hides the loading indicator itself,
			// right after the group headers are shown (and before the cards are loaded).
			if (HasError)
				_component.SetStatus("friends.error");
			else if (Groups.Length == 0)
				_component.SetStatus("friends.empty");

			await _component.UpdateContent();
		}
	}
}
