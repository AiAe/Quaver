/*
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 * Copyright (c) Swan & The Quaver Team <support@quavergame.com>.
 */

using System;
using System.Collections.Generic;
using System.Linq;
using Quaver.Shared.Config;
using Quaver.Shared.Graphics.Notifications;
using Quaver.Shared.Graphics.Overlays.Hub;
using Quaver.Shared.Online;
using Wobble;
using Wobble.Graphics.UI.Dialogs;

namespace Quaver.Shared.Screens.Download
{
    public static class MapsetDownloadManager
    {
        /// <summary>
        /// Lock of <see cref="CurrentDownloads"/>
        /// </summary>
        private static object Lock { get; } = new();

        /// <summary>
        ///     All of the currently downloading mapsets.
        /// </summary>
        internal static List<MapsetDownload> CurrentDownloads { get; } = new();

        public static HashSet<MapsetDownload> CurrentActiveDownloads { get; } = new();

        /// <summary>
        ///    The amount of mapsets able to be downloaded at once.
        /// </summary>
        public static int MAX_CONCURRENT_DOWNLOADS => OnlineManager.IsDonator ? 6 : 5;

        /// <summary>
        ///     Event invoked when a download has been added to the manager
        /// </summary>
        public static event EventHandler<MapsetDownloadAddedEventArgs> DownloadAdded;

        /// <summary>
        ///     Event invoked when the download queue becomes empty.
        /// </summary>
        public static event EventHandler QueueEmptied;

        public static MapsetDownload Download(int id, string artist, string title)
        {
            // Require login in order to download.
            if (!OnlineManager.Connected)
            {
                NotificationManager.Show(NotificationLevel.Error, "You must be logged in to download mapsets!");
                return null;
            }

            var download = ManipulateCurrentDownloads(currentDownloads =>
            {
                if (currentDownloads.Any(x => x.MapsetId == id))
                    return null;

                var download =
                    new MapsetDownload(id, artist, title, CurrentActiveDownloads.Count < MAX_CONCURRENT_DOWNLOADS);

                currentDownloads.Insert(0, download);
                return download;
            });

            if (download == null)
                return null;

            DownloadAdded?.Invoke(typeof(MapsetDownloadManager), new MapsetDownloadAddedEventArgs(download));

            return download;
        }

        public static T ManipulateCurrentDownloads<T>(Func<List<MapsetDownload>, T> f)
        {
            lock (Lock)
            {
                return f(CurrentDownloads);
            }
        }

        public static bool IsMapsetInQueue(int mapsetId)
        {
            return ManipulateCurrentDownloads(c => c.Any(x => x.MapsetId == mapsetId));
        }

        internal static void MarkDownloadActive(MapsetDownload download)
        {
            lock (Lock)
                CurrentActiveDownloads.Add(download);
        }

        internal static void MarkDownloadInactive(MapsetDownload download)
        {
            lock (Lock)
                CurrentActiveDownloads.Remove(download);
        }

        internal static void RemoveFromQueue(MapsetDownload download)
        {
            bool isEmpty;

            lock (Lock)
            {
                CurrentDownloads.Remove(download);
                CurrentActiveDownloads.Remove(download);
                isEmpty = CurrentDownloads.Count == 0;
            }

            StartNextQueuedDownload();

            if (isEmpty)
                QueueEmptied?.Invoke(typeof(MapsetDownloadManager), EventArgs.Empty);
        }

        /// <summary>
        ///     Starts the next queued download if capacity is available, independently of any hub UI.
        /// </summary>
        public static void StartNextQueuedDownload()
        {
            MapsetDownload next = null;

            lock (Lock)
            {
                if (CurrentActiveDownloads.Count >= MAX_CONCURRENT_DOWNLOADS)
                    return;

                for (var i = CurrentDownloads.Count - 1; i >= 0; i--)
                {
                    if (!CurrentDownloads[i].HasDownloadEverStarted)
                    {
                        next = CurrentDownloads[i];
                        break;
                    }
                }
            }

            next?.Download();
        }

        /// <summary>
        /// </summary>
        /// <returns></returns>
        public static MapsetDownload DownloadSharedMultiplayerMapset(string artist, string title)
        {
            // Require login in order to download.
            if (!OnlineManager.Connected)
            {
                NotificationManager.Show(NotificationLevel.Error, "You must be logged in to download mapsets!");
                return null;
            }

            if (OnlineManager.CurrentGame == null)
                return null;

            var download = ManipulateCurrentDownloads(currentDownloads =>
            {
                if (currentDownloads.Any(x => x.MapsetId == -OnlineManager.CurrentGame.GameId))
                    return null;

                var download = new MultiplayerSharedMapsetDownload(-OnlineManager.CurrentGame.GameId, artist, title,
                    CurrentActiveDownloads.Count < MAX_CONCURRENT_DOWNLOADS);

                currentDownloads.Insert(0, download);

                return download;
            });

            if (download == null)
                return null;

            DownloadAdded?.Invoke(typeof(MapsetDownloadManager), new MapsetDownloadAddedEventArgs(download));

            return download;
        }

        /// <summary>
        /// </summary>
        public static void OpenOnlineHub()
        {
            var game = (QuaverGame)GameBase.Game;

            if (ConfigManager.UseNewScreens.Value)
                return;

            game.EnsureLegacyOverlays();
            game.OnlineHub.SelectSection(OnlineHubSectionType.ActiveDownloads);

            if (game.OnlineHub.IsOpen || game.CurrentScreen.Type == QuaverScreenType.Download)
                return;

            DialogManager.Show(new OnlineHubDialog());
        }
    }
}