using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Nox.CCK.Utils;
using Nox.Users;

namespace Nox.Social.Clients {
	internal sealed class FriendsSnapshot {
		public IUser[] Users;
		public IFavorites[] Groups;
	}

	internal static class FriendsCache {
		private const int PageSize = 50;
		private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

		private static FriendsSnapshot _cache;
		private static DateTime _cachedAt;
		private static UniTask<FriendsSnapshot>? _inflight;

		public static void Invalidate() {
			_cache = null;
			_inflight = null;
		}

		public static async UniTask<FriendsSnapshot> Get(bool force = false, Action<FriendsSnapshot> onProgress = null) {
			if (!force && _cache != null && DateTime.UtcNow - _cachedAt < Lifetime)
				return _cache;

			if (_inflight == null)
				_inflight = Load(onProgress);

			try {
				var snapshot = await _inflight.Value;
				if (snapshot == null)
					return _cache;

				_cache = snapshot;
				_cachedAt = DateTime.UtcNow;
				return snapshot;
			} finally {
				_inflight = null;
			}
		}

		private static async UniTask<FriendsSnapshot> Load(Action<FriendsSnapshot> onProgress) {
			var api = Client.UserAPI;
			if (api == null)
				return null;

			var groupsTask = api.GetFavoriteGroups();

			var first = await api.FetchFriends(0, PageSize);
			if (first == null) {
				try {
					await groupsTask;
				} catch {
					// ignored
				}
				return null;
			}

			var users = new List<IUser>();
			var seen = new HashSet<Identifier>();
			Collect(first, users, seen);

			var groups = await groupsTask ?? Array.Empty<IFavorites>();

			if (users.Count > 0)
				onProgress?.Invoke(new FriendsSnapshot { Users = users.ToArray(), Groups = groups });

			var limit = first.Limit == 0 ? PageSize : first.Limit;
			var pending = new List<UniTask<ISearchResponse>>();
			for (var offset = first.Offset + limit; offset < first.Total; offset += limit) {
				var pageOffset = offset;
				pending.Add(api.FetchFriends(pageOffset, limit));
			}

			if (pending.Count > 0) {
				var pages = await UniTask.WhenAll(pending.ToArray());
				foreach (var page in pages)
					Collect(page, users, seen);
			}

			return new FriendsSnapshot { Users = users.ToArray(), Groups = groups };
		}

		private static void Collect(ISearchResponse page, List<IUser> users, HashSet<Identifier> seen) {
			if (page?.Items == null)
				return;

			foreach (var user in page.Items) {
				if (user == null || !seen.Add(user.Identifier))
					continue;
				users.Add(user);
			}
		}
	}
}
