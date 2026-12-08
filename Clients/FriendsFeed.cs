using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nox.CCK.Language;
using Nox.CCK.Mods.Events;
using Nox.CCK.Utils;
using Nox.UI.Declarative;
using Nox.Users;

namespace Nox.Social.Clients {
	public readonly struct FriendEntry {
		public readonly string Name;
		public readonly string Presence;
		public readonly string Thumbnail;
		public readonly string Banner;
		public readonly string[] Groups;
		public readonly UnityEngine.Color? Color;
		public readonly IUser User;

		public FriendEntry(IUser user, string presence, string[] groups) {
			User      = user;
			Presence  = presence;
			Groups    = groups ?? Array.Empty<string>();
			Name      = user?.Display ?? user?.Username ?? user?.Identifier.ToString();
			Thumbnail = user?.Thumbnail;
			Banner    = user?.Banner;

			var status = user?.Presence?.Status ?? UserStatus.NONE;
			Color = status == UserStatus.NONE ? null : status.ToColor();
		}
	}

	public readonly struct FavoriteGroup {
		public readonly string Key;
		public readonly string Label;

		public FavoriteGroup(string key, string label) {
			Key   = key;
			Label = label;
		}
	}

	public sealed class FriendsFeed {
		public FriendEntry[] Entries { get; internal set; } = Array.Empty<FriendEntry>();
		public FavoriteGroup[] Groups { get; internal set; } = Array.Empty<FavoriteGroup>();
	}

	public static class Friends {
		public const string All = "all";

		/// <summary>
		/// Whether a session is open. Without one the list stays empty for a reason the player has to fix, which
		/// is not the same as having no friend yet.
		/// </summary>
		public static bool IsConnected
			=> Client.UserAPI?.Current != null;

		/// <summary>Opens the login page of the tab showing the list.</summary>
		public static void Login(ITab tab)
			=> tab?.Navigate("login");

		private static readonly Dictionary<Action, EventSubscription> _watchers = new();

		/// <summary>Calls <paramref name="handler"/> when the session or the friends change.</summary>
		public static void Watch(Action handler) {
			if (handler == null || _watchers.ContainsKey(handler))
				return;

			var events = Client.API?.EventAPI;

			if (events == null)
				return;

			_watchers[handler] = events.Subscribe("user_update", _ => handler());
		}

		/// <summary>Stops the watch registered by <see cref="Watch"/>.</summary>
		public static void Unwatch(Action handler) {
			if (handler == null || !_watchers.TryGetValue(handler, out var subscription))
				return;

			_watchers.Remove(handler);
			Client.API?.EventAPI?.Unsubscribe(subscription);
		}

		public static async UniTask<FriendsFeed> Load(CancellationToken token, bool force = false) {
			var snapshot = await FriendsCache.Get(force);

			if (token.IsCancellationRequested || snapshot?.Users == null)
				return null;

			var groups = new List<FavoriteGroup>();
			var rank   = new Dictionary<Identifier, int>();
			var membership = new Dictionary<Identifier, List<string>>();

			foreach (var group in snapshot.Groups ?? Array.Empty<IFavorites>()) {
				if (string.IsNullOrEmpty(group.Key) || group.Key == All || groups.Any(g => g.Key == group.Key))
					continue;

				groups.Add(new FavoriteGroup(group.Key, group.Label));

				foreach (var value in group.Values ?? Array.Empty<Identifier>()) {
					if (!rank.ContainsKey(value))
						rank[value] = rank.Count;

					if (!membership.TryGetValue(value, out var keys))
						membership[value] = keys = new List<string>(2);

					if (!keys.Contains(group.Key))
						keys.Add(group.Key);
				}
			}

			var entries = new List<FriendEntry>(snapshot.Users.Length);

			foreach (var user in snapshot.Users) {
				if (user == null)
					continue;

				membership.TryGetValue(user.Identifier, out var keys);

				entries.Add(
					new FriendEntry(
						user,
						PresenceText(user),
						keys?.ToArray()
					)
				);
			}

			entries.Sort(
				(a, b) => {
					var left  = rank.TryGetValue(a.User.Identifier, out var la) ? la : int.MaxValue;
					var right = rank.TryGetValue(b.User.Identifier, out var lb) ? lb : int.MaxValue;

					if (left != right)
						return left.CompareTo(right);

					return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
				}
			);

			return new FriendsFeed { Entries = entries.ToArray(), Groups = groups.ToArray() };
		}

		public static FriendEntry[] Select(FriendsFeed feed, string group) {
			if (feed?.Entries == null)
				return Array.Empty<FriendEntry>();

			if (string.IsNullOrEmpty(group) || group == All)
				return feed.Entries;

			return feed.Entries.Where(entry => Array.IndexOf(entry.Groups, group) >= 0).ToArray();
		}

		public static bool HasGroup(FriendsFeed feed, string group)
			=> group == All || (feed?.Groups != null && feed.Groups.Any(g => g.Key == group));

		public static void Open(FriendEntry entry, ITab tab) {
			if (entry.User == null)
				return;

			tab?.Navigate("users", ("user", entry.User));
		}

		private static string PresenceText(IUser user) {
			var text = user.Presence?.Text;

			if (!string.IsNullOrEmpty(text))
				return text;

			var status = user.Presence?.Status ?? UserStatus.NONE;
			var label  = LanguageManager.Get("presence." + status.ToString());

			return label.StartsWith('[') ? null : label;
		}
	}
}
