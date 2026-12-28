using System;
using System.Collections.Generic;
using System.Linq;
using Quaver.Server.Client.Structures;
using Quaver.Shared.Config;
using Quaver.Shared.Graphics.Notifications;
using Quaver.Shared.Graphics.Overlays.Chatting;
using Quaver.Shared.Graphics.Overlays.V2Chatting;
using Quaver.Shared.Graphics.Overlays.V2Hub;
using Quaver.Shared.Online.Chat;
using Quaver.Shared.Screens.Download;
using Wobble;
using Wobble.Graphics.UI.Dialogs;

namespace Quaver.Shared.Graphics.Overlays.Hub
{
    /// <summary>
    ///     Lightweight non-UI state for online hub unread badges and incoming direct message notifications.
    ///     Allows V2 screens to track unread indicators and DM toasts without constructing legacy V1 overlays.
    /// </summary>
    public static class OnlineHubUnreadState
    {
        private static readonly object SyncLock = new object();
        private static readonly HashSet<OnlineHubSectionType> UnreadSections = new HashSet<OnlineHubSectionType>();
        private static bool _initialized;

        public static bool HasUnreadSections
        {
            get
            {
                lock (SyncLock)
                    return UnreadSections.Count > 0;
            }
        }

        public static event EventHandler? UnreadStateChanged;

        public static void Initialize()
        {
            lock (SyncLock)
            {
                if (_initialized)
                    return;

                _initialized = true;
            }

            NotificationManager.NotificationMissed += OnNotificationMissed;
            MapsetDownloadManager.DownloadAdded += OnDownloadAdded;
            MapsetDownloadManager.QueueEmptied += OnDownloadQueueEmptied;
            ChatSession.DirectMessageReceived += OnDirectMessageReceived;
        }

        public static void Shutdown()
        {
            lock (SyncLock)
            {
                if (!_initialized)
                    return;

                _initialized = false;
                UnreadSections.Clear();
            }

            NotificationManager.NotificationMissed -= OnNotificationMissed;
            MapsetDownloadManager.DownloadAdded -= OnDownloadAdded;
            MapsetDownloadManager.QueueEmptied -= OnDownloadQueueEmptied;
            ChatSession.DirectMessageReceived -= OnDirectMessageReceived;
        }

        public static bool IsUnread(OnlineHubSectionType type)
        {
            lock (SyncLock)
                return UnreadSections.Contains(type);
        }

        public static void MarkUnread(OnlineHubSectionType type)
        {
            bool changed;
            lock (SyncLock)
                changed = UnreadSections.Add(type);

            if (changed)
                UnreadStateChanged?.Invoke(null, EventArgs.Empty);
        }

        public static void MarkRead(OnlineHubSectionType type)
        {
            bool changed;
            lock (SyncLock)
                changed = UnreadSections.Remove(type);

            if (changed)
                UnreadStateChanged?.Invoke(null, EventArgs.Empty);
        }

        private static void OnNotificationMissed(object? sender, NotificationMissedEventArgs e)
        {
            var v2Hub = DialogManager.Dialogs.OfType<OverlayDialog>().FirstOrDefault();
            if (v2Hub != null && v2Hub.SelectedTab == HubPanel.HubSection.Notifications)
                return;

            MarkUnread(OnlineHubSectionType.Notifications);
        }

        private static void OnDownloadAdded(object? sender, MapsetDownloadAddedEventArgs e)
        {
            // V2 hub does not currently expose an ActiveDownloads tab to clear this unread state.
            if (ConfigManager.UseNewScreens.Value)
                return;

            MarkUnread(OnlineHubSectionType.ActiveDownloads);
        }

        private static void OnDownloadQueueEmptied(object? sender, EventArgs e) =>
            MarkRead(OnlineHubSectionType.ActiveDownloads);

        private static void OnDirectMessageReceived(ChatChannel channel, ChatMessage message)
        {
            var v2ChatOpen = DialogManager.Dialogs.OfType<ChatV2Dialog>().Any();
            var legacyChatOpen = OnlineChat.Instance?.IsOpen == true;
            if (ConfigManager.UseNewScreens.Value ? v2ChatOpen : legacyChatOpen)
                return;

            NotificationManager.Show(NotificationLevel.Info,
                $"{message.SenderName} has sent you a message.", (sender, args) =>
                {
                    if (ChatSession.JoinedChannels.Value.Contains(channel))
                        ChatSession.ActiveChannel.Value = channel;

                    if (ConfigManager.UseNewScreens.Value)
                    {
                        DialogManager.Dialogs.OfType<OverlayDialog>().LastOrDefault()?.Close();

                        if (!DialogManager.Dialogs.OfType<ChatV2Dialog>().Any())
                            DialogManager.Show(new ChatV2Dialog());
                    }
                    else if (!DialogManager.Dialogs.OfType<OnlineHubDialog>().Any())
                        DialogManager.Show(new OnlineHubDialog());
                }, type: NotificationType.DirectMessage, senderName: message.SenderName,
                senderSteamId: message.Sender?.OnlineUser?.SteamId ?? 0,
                detailText: message.Message);
        }
    }
}
