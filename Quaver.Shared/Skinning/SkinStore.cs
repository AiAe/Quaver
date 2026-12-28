/*
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 * Copyright (c) Swan & The Quaver Team <support@quavergame.com>.
*/

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using IniFileParser;
using IniFileParser.Exceptions;
using IniFileParser.Model;
using Microsoft.Xna.Framework.Graphics;
using MoreLinq.Extensions;
using Quaver.API.Enums;
using Quaver.API.Helpers;
using Quaver.Shared.Assets;
using Quaver.Shared.Config;
using Quaver.Shared.Graphics.Notifications;
using Quaver.Shared.Skinning.Menus;
using SkiaSharp;
using Wobble;
using Wobble.Assets;
using Wobble.Audio.Samples;
using Wobble.Graphics.Sprites;
using Wobble.Graphics.UI.Form;
using Wobble.Logging;

namespace Quaver.Shared.Skinning
{
    public class SkinStore
    {
        /// <summary>
        ///     The folder name of the skin
        /// </summary>
        public string Skin { get; }

        /// <summary>
        ///     The directory of the skin.
        /// </summary>
        public string Dir
        {
            get
            {
                if (ConfigManager.UseSteamWorkshopSkin == null)
                    return "";

                if (!ConfigManager.UseSteamWorkshopSkin.Value)
                    return $"{ConfigManager.SkinDirectory.Value}/{Skin}";

                return $"{ConfigManager.SteamWorkshopDirectory.Value}/{Skin}";
            }
        }

        // byte[].GetHashCode() is unreliable so we use int instead
        private readonly Dictionary<int, Texture2D> _textureCache = new();
        private readonly Dictionary<string, string[]> _directoryFilesCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _loadLock = new();
        private readonly bool _editor;
        private int _cacheCount = 0;
        private UniversalSkinElementsLoadFlags _loadedUniversalFlags;

        /// <summary>
        ///     The skin.ini file.
        /// </summary>
        internal IniData Config { get; private set; }

        /// <summary>
        ///     Lazy-loaded dictionary of key-mode skins (SharedK and 1K-10K).
        /// </summary>
        internal SkinKeysCollection Keys { get; }

        private SkinMenuBorder _menuBorder;
        private bool _menuBorderLoaded;

        private SkinMenuMain _mainMenu;
        private bool _mainMenuLoaded;

        private SkinMenuResults _results;
        private bool _resultsLoaded;

        private SkinMenuSongSelect _songSelect;
        private bool _songSelectLoaded;

        /// <summary>
        ///     Skinning for the menu borders
        /// </summary>
        internal SkinMenuBorder MenuBorder => GetLazyMenu(ref _menuBorder, ref _menuBorderLoaded, () => new SkinMenuBorder(this, Config));

        /// <summary>
        ///     Skinning for the main menu
        /// </summary>
        internal SkinMenuMain MainMenu => GetLazyMenu(ref _mainMenu, ref _mainMenuLoaded, () => new SkinMenuMain(this, Config));

        /// <summary>
        ///     Skinning for the Results menu
        /// </summary>
        internal SkinMenuResults Results => GetLazyMenu(ref _results, ref _resultsLoaded, () => new SkinMenuResults(this, Config));

        /// <summary>
        ///     Skinning for the song select menu
        /// </summary>
        internal SkinMenuSongSelect SongSelect => GetLazyMenu(ref _songSelect, ref _songSelectLoaded, () => new SkinMenuSongSelect(this, Config));

        /// <summary>
        ///     The name of the skin.
        /// </summary>
        internal string Name { get; private set; } = "Default Quaver Skin";

        /// <summary>
        ///     The author of the skin.
        /// </summary>
        internal string Author { get; private set; } = "Quaver Team";

        /// <summary>
        ///     The version of the skin.
        /// </summary>
        internal string Version { get; private set; } = "v0.1";

        /// <summary>
        ///     Regular expression for spritesheets
        /// </summary>
        /// <param name="element"></param>
        /// <returns></returns>
        internal static string SpritesheetRegex(string element) => $@"^{element}@(\d+)x(\d+).png$";

        /// <summary>
        ///     The user's mouse cursor.
        /// </summary>
        internal Texture2D Cursor { get; private set; }

        /// <summary>
        ///     Whether the cursor should be centered.
        /// </summary>
        internal bool CenterCursor { get; private set; }

        /// <summary>
        ///     Whether the skin uses its own backgrounds.
        /// </summary>
        internal bool UseSkinBackgrounds { get; private set; }

        private readonly Dictionary<Grade, Texture2D> _grades = new Dictionary<Grade, Texture2D>();
        private readonly Dictionary<Grade, Texture2D> _gradesLarge = new Dictionary<Grade, Texture2D>();
        private Texture2D _hitBubbles;
        private List<TextureRegion> _hitBubblesBackground;
        private readonly Dictionary<Judgement, List<TextureRegion>> _judgements = [];
        private readonly Texture2D[] _scoreDisplayNumbers = new Texture2D[10];
        private Texture2D _scoreDisplayDecimal;
        private Texture2D _scoreDisplayPercent;
        private readonly Texture2D[] _comboDisplayNumbers = new Texture2D[10];
        private readonly Texture2D[] _songTimeDisplayNumbers = new Texture2D[10];
        private Texture2D _songTimeDisplayColon;
        private Texture2D _songTimeDisplayMinus;
        private Texture2D _pauseBackground;
        private Texture2D _pauseContinue;
        private Texture2D _pauseRetry;
        private Texture2D _pauseBack;
        private readonly Dictionary<Judgement, Texture2D> _judgementOverlay = new Dictionary<Judgement, Texture2D>();
        private readonly Dictionary<Judgement, Texture2D> _judgementOverlayBackground = new Dictionary<Judgement, Texture2D>();
        private Texture2D _scoreboard;
        private Texture2D _scoreboardOther;
        private Texture2D _scoreboardRedTeam;
        private Texture2D _scoreboardRedTeamOther;
        private Texture2D _scoreboardBlueTeam;
        private Texture2D _scoreboardBlueTeamOther;
        private Texture2D _scoreboardAvatarMask;
        private List<TextureRegion> _healthBarBackground;
        private List<TextureRegion> _healthBarForeground;
        private List<TextureRegion> _skip;
        private List<Texture2D> _comboAlerts;
        private Texture2D _battleRoyaleEliminated;
        private Texture2D _battleRoyaleWarning;
        private Texture2D _epilepsyWarning;
        private Texture2D _epilepsyWarningIcon;
        private List<string> _backgroundPaths;

        /// <summary>
        ///     Grade Textures.
        /// </summary>
        internal Dictionary<Grade, Texture2D> Grades
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Grade);
                return _grades;
            }
        }

        /// <summary>
        ///     Grade Textures for Results.
        /// </summary>
        internal Dictionary<Grade, Texture2D> GradesLarge
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Grade);
                return _gradesLarge;
            }
        }

        /// <summary>
        ///     Hit bubble texture.
        /// </summary>
        internal Texture2D HitBubbles
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.HitBubble);
                return _hitBubbles;
            }
        }

        /// <summary>
        ///     The hit bubbles background.
        /// </summary>
        internal List<TextureRegion> HitBubblesBackground
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.HitBubble);
                return _hitBubblesBackground;
            }
        }

        /// <summary>
        ///     Judgement animation elements
        /// </summary>
        internal Dictionary<Judgement, List<TextureRegion>> Judgements
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Judgements);
                return _judgements;
            }
        }

        /// <summary>
        ///     The numbers that display the user's current score.
        /// </summary>
        internal Texture2D[] ScoreDisplayNumbers
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.NumberDisplays);
                return _scoreDisplayNumbers;
            }
        }

        /// <summary>
        ///     The decimal "." character in the score display.
        /// </summary>
        internal Texture2D ScoreDisplayDecimal
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.NumberDisplays);
                return _scoreDisplayDecimal;
            }
        }

        /// <summary>
        ///     The percent "%" character in the score display.
        /// </summary>
        internal Texture2D ScoreDisplayPercent
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.NumberDisplays);
                return _scoreDisplayPercent;
            }
        }

        /// <summary>
        ///     The numbers that display the user's current combo
        /// </summary>
        internal Texture2D[] ComboDisplayNumbers
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.NumberDisplays);
                return _comboDisplayNumbers;
            }
        }

        /// <summary>
        ///     The numbers that display the current song time.
        /// </summary>
        internal Texture2D[] SongTimeDisplayNumbers
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.NumberDisplays);
                return _songTimeDisplayNumbers;
            }
        }

        /// <summary>
        ///     The ":" character displayed in the song time display.
        /// </summary>
        internal Texture2D SongTimeDisplayColon
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.NumberDisplays);
                return _songTimeDisplayColon;
            }
        }

        /// <summary>
        ///     The minus "-" character displayed in the song time display.
        /// </summary>
        internal Texture2D SongTimeDisplayMinus
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.NumberDisplays);
                return _songTimeDisplayMinus;
            }
        }

        /// <summary>
        ///     The user's background displayed during the pause menu.
        /// </summary>
        internal Texture2D PauseBackground
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Pause);
                return _pauseBackground;
            }
        }

        /// <summary>
        ///     The continue button displayed in the pause menu
        /// </summary>
        internal Texture2D PauseContinue
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Pause);
                return _pauseContinue;
            }
        }

        /// <summary>
        ///     The retry button displayed in the pause menu
        /// </summary>
        internal Texture2D PauseRetry
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Pause);
                return _pauseRetry;
            }
        }

        /// <summary>
        ///     The back button displayed in the pause menu.
        /// </summary>
        internal Texture2D PauseBack
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Pause);
                return _pauseBack;
            }
        }

        /// <summary>
        ///     The overlay that displayed the judgement counts.
        /// </summary>
        internal Dictionary<Judgement, Texture2D> JudgementOverlay
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Judgements);
                return _judgementOverlay;
            }
        }

        /// <summary>
        ///     The background of the judgement overlay.
        /// </summary>
        internal Dictionary<Judgement, Texture2D> JudgementOverlayBackground
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Judgements);
                return _judgementOverlayBackground;
            }
        }

        /// <summary>
        ///     The scoreboard displayed on the screen for the player.
        /// </summary>
        internal Texture2D Scoreboard
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Scoreboard);
                return _scoreboard;
            }
        }

        /// <summary>
        ///     The scoreboard displayed for other players.
        /// </summary>
        internal Texture2D ScoreboardOther
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Scoreboard);
                return _scoreboardOther;
            }
        }

        /// <summary>
        ///     The scoreboard for the red team
        /// </summary>
        internal Texture2D ScoreboardRedTeam
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Scoreboard);
                return _scoreboardRedTeam;
            }
            set => _scoreboardRedTeam = value;
        }

        /// <summary>
        ///     The scoreboard for the red team (other players)
        /// </summary>
        internal Texture2D ScoreboardRedTeamOther
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Scoreboard);
                return _scoreboardRedTeamOther;
            }
            set => _scoreboardRedTeamOther = value;
        }

        /// <summary>
        ///     The scoreboard for the blue team
        /// </summary>
        internal Texture2D ScoreboardBlueTeam
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Scoreboard);
                return _scoreboardBlueTeam;
            }
            set => _scoreboardBlueTeam = value;
        }

        /// <summary>
        ///     The scoreboard for the blue team (other players)
        /// </summary>
        internal Texture2D ScoreboardBlueTeamOther
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Scoreboard);
                return _scoreboardBlueTeamOther;
            }
            set => _scoreboardBlueTeamOther = value;
        }

        /// <summary>
        ///     The avatar mask for scoreboard avatars.
        /// </summary>
        internal Texture2D ScoreboardAvatarMask
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Scoreboard);
                return _scoreboardAvatarMask;
            }
        }

        /// <summary>
        ///     The health bar displayed in the background. (Non-Moving one.)
        /// </summary>
        internal List<TextureRegion> HealthBarBackground
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.HealthBar);
                return _healthBarBackground;
            }
        }

        /// <summary>
        ///     The health bar displayed in the foreground (Moving)
        /// </summary>
        internal List<TextureRegion> HealthBarForeground
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.HealthBar);
                return _healthBarForeground;
            }
        }

        /// <summary>
        ///     Skip animation when user is on a break.
        /// </summary>
        internal List<TextureRegion> Skip
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Skip);
                return _skip;
            }
        }

        /// <summary>
        ///     Displayed when the user achieves high combos
        /// </summary>
        internal List<Texture2D> ComboAlerts
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.ComboAlert);
                return _comboAlerts;
            }
        }

        /// <summary>
        ///     Displayed when being eliminated from battle royale
        /// </summary>
        internal Texture2D BattleRoyaleEliminated
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.MultiplayerElements);
                return _battleRoyaleEliminated;
            }
        }

        /// <summary>
        ///     Displayed when in danger of being eliminated
        /// </summary>
        internal Texture2D BattleRoyaleWarning
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.MultiplayerElements);
                return _battleRoyaleWarning;
            }
        }

        /// <summary>
        ///     Displayed on maps with potentially seizure-inducing visuals.
        /// </summary>
        internal Texture2D EpilepsyWarning
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.MultiplayerElements);
                return _epilepsyWarning;
            }
        }

        /// <summary>
        ///     Icon displayed on the epilepsy warning.
        /// </summary>
        internal Texture2D EpilepsyWarningIcon
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.MultiplayerElements);
                return _epilepsyWarningIcon;
            }
        }

        /// <summary>
        ///     Backgrounds for the skin. Only loaded if UseSkinBackgrounds is true.
        /// </summary>
        internal List<string> BackgroundPaths
        {
            get
            {
                EnsureUniversalLoaded(UniversalSkinElementsLoadFlags.Backgrounds);
                return _backgroundPaths;
            }
        }

        /// <summary>
        ///     Sound effect elements.
        /// </summary>
        internal AudioSample SoundHit { get; private set; }
        internal AudioSample SoundHitClap { get; private set; }
        internal AudioSample SoundHitWhistle { get; private set; }
        internal AudioSample SoundHitFinish { get; private set; }
        internal AudioSample SoundComboBreak { get; private set; }
        internal AudioSample SoundMineExplode { get; private set; }
        internal AudioSample SoundApplause { get; private set; }
        internal AudioSample SoundScreenshot { get; private set; }
        internal AudioSample SoundClick { get; private set; }
        internal AudioSample SoundSelect { get; private set; }
        internal AudioSample SoundBack { get; private set; }
        internal AudioSample SoundHover { get; private set; }
        internal AudioSample SoundFailure { get; private set; }
        internal AudioSample SoundRetry { get; private set; }
        internal List<AudioSample> SoundComboAlerts { get; private set; }
        internal List<AudioSample> SoundMenuKeyClick { get; private set; }

        /// <summary>
        ///     Ctor - Loads up a skin from a given directory.
        ///     Key-mode skins, legacy menu skins, and unloaded universal elements are loaded lazily on first access.
        /// </summary>
        internal SkinStore(string skin = null, bool editor = false, UniversalSkinElementsLoadFlags loadFlags = UniversalSkinElementsLoadFlags.All)
        {
            Stopwatch totalSW = new();
            totalSW.Restart();

            _editor = editor;
            Skin = string.IsNullOrEmpty(skin) ? ConfigManager.Skin?.Value : skin;
            LoadConfig();

            Keys = new SkinKeysCollection(this);
            LoadUniversalElements(loadFlags);

            // Change cursor image.
            GameBase.Game.GlobalUserInterface.Cursor.Image = Cursor;
            GameBase.Game.GlobalUserInterface.Cursor.Center = CenterCursor;

            totalSW.Stop();

            Logger.Important($"skin initial load time: {(double)totalSW.ElapsedTicks / Stopwatch.Frequency * 1000d:0.00} ms [{_cacheCount}]",
                LogType.Runtime);
        }

        private TMenu GetLazyMenu<TMenu>(ref TMenu field, ref bool loaded, Func<TMenu> factory) where TMenu : class
        {
            if (loaded)
                return field;

            lock (_loadLock)
            {
                if (!loaded)
                {
                    try
                    {
                        field = factory();
                    }
                    catch (Exception e)
                    {
                        Logger.Error(e, LogType.Runtime);
                    }

                    loaded = true;
                }

                return field;
            }
        }

        internal SkinKeys LoadKeysMode(GameMode mode, SkinKeys? fallback)
        {
            var defaultSkin = _editor ? ConfigManager.DefaultEditorSkin.Value?.ToString() : null;
            return new SkinKeys(this, mode, fallback, defaultSkin);
        }

        /// <summary>
        ///     Loads up the config file and its default elements.
        /// </summary>
        private void LoadConfig()
        {
            const string name = "skin.ini";

            if (!File.Exists($"{Dir}/{name}"))
                return;

            try
            {
                Config = new IniFileParser.IniFileParser(new ConcatenateDuplicatedKeysIniDataParser()).ReadFile($"{Dir}/{name}");

                // Parse very general things in config.
                Name = ConfigHelper.ReadString(Name, Config["General"]["Name"]);
                Author = ConfigHelper.ReadString(Author, Config["General"]["Author"]);
                Version = ConfigHelper.ReadString(Version, Config["General"]["Version"]);
                CenterCursor = ConfigHelper.ReadBool(false, Config["General"]["CenterCursor"]);
                UseSkinBackgrounds = ConfigHelper.ReadBool(false, Config["General"]["UseSkinBackgrounds"]);
            }
            catch (Exception e)
            {
                Logger.Error(e, LogType.Runtime);
            }
        }

        /// <summary>
        ///     Loads universal skin elements used across every single game mode.
        /// </summary>
        private void LoadUniversalElements(UniversalSkinElementsLoadFlags loadFlags)
        {
            const string cursor = "main-cursor";
            Cursor = LoadSingleTexture($"{Dir}/Cursor/{cursor}", $"Quaver.Resources/Textures/Skins/Shared/Cursor/{cursor}.png");

            if (loadFlags != UniversalSkinElementsLoadFlags.None)
                EnsureUniversalLoaded(loadFlags);
        }

        private void EnsureUniversalLoaded(UniversalSkinElementsLoadFlags loadFlags)
        {
            if ((_loadedUniversalFlags & loadFlags) == loadFlags)
                return;

            lock (_loadLock)
            {
                var missing = loadFlags & ~_loadedUniversalFlags;
                if (missing == UniversalSkinElementsLoadFlags.None)
                    return;

                if (missing.HasFlag(UniversalSkinElementsLoadFlags.Grade)) LoadGradeElements();
                if (missing.HasFlag(UniversalSkinElementsLoadFlags.HitBubble)) LoadHitBubbleElements();
                if (missing.HasFlag(UniversalSkinElementsLoadFlags.Judgements)) LoadJudgements();
                if (missing.HasFlag(UniversalSkinElementsLoadFlags.NumberDisplays)) LoadNumberDisplays();
                if (missing.HasFlag(UniversalSkinElementsLoadFlags.Pause)) LoadPause();
                if (missing.HasFlag(UniversalSkinElementsLoadFlags.Scoreboard)) LoadScoreboard();
                if (missing.HasFlag(UniversalSkinElementsLoadFlags.HealthBar)) LoadHealthBar();
                if (missing.HasFlag(UniversalSkinElementsLoadFlags.Skip)) LoadSkip();
                if (missing.HasFlag(UniversalSkinElementsLoadFlags.ComboAlert)) LoadComboAlert();
                if (missing.HasFlag(UniversalSkinElementsLoadFlags.MultiplayerElements)) LoadMultiplayerElements();
                if (missing.HasFlag(UniversalSkinElementsLoadFlags.Backgrounds)) LoadBackgrounds();
                if (missing.HasFlag(UniversalSkinElementsLoadFlags.SoundEffects)) LoadSoundEffects();

                _loadedUniversalFlags |= missing;
            }
        }

        private Texture2D GetTextureFromCacheOr(byte[] buffer, Func<byte[], Texture2D> func)
        {
            var md5 = MD5.HashData(buffer);

            var hash = new HashCode();
            hash.AddBytes(md5);
            int hc = hash.ToHashCode();

            lock (_textureCache)
            {
                if (_textureCache.TryGetValue(hc, out var cached))
                {
                    _cacheCount++;
                    return cached;
                }
            }

            Texture2D texture = func(buffer);

            lock (_textureCache)
            {
                if (_textureCache.TryGetValue(hc, out var existing))
                {
                    texture.Dispose();
                    _cacheCount++;
                    return existing;
                }

                _textureCache.Add(hc, texture);
            }

            return texture;
        }

        /// <summary>
        ///     Loads a single texture element.
        /// </summary>
        /// <param name="path"></param>
        /// <param name="resource"></param>
        /// <param name="extension"></param>
        internal Texture2D LoadSingleTexture(string path, string resource, Texture2D? fallback = null, string extension = ".png")
        {
            path += extension;

            try
            {
                byte[] buffer;
                if (File.Exists(path))
                {
                    buffer = File.ReadAllBytes(path);
                }
                else
                {
                    if (fallback != null)
                    {
                        return fallback;
                    }
                    buffer = GameBase.Game.Resources.Get(resource);
                    if (buffer == null)
                    {
                        return UserInterface.BlankBox;
                    }
                }
                return GetTextureFromCacheOr(buffer, AssetLoader.LoadTexture2D);
            }
            catch (Exception)
            {
                Logger.Warning($"Failed to load: {resource}. Using default!", LogType.Runtime, false);
                return UserInterface.BlankBox;
            }
        }

        /// <summary>
        ///     Loads a single texture element.
        /// </summary>
        /// <param name="path"></param>
        /// <param name="resource"></param>
        /// <param name="extension"></param>
        internal TextureRegion LoadSingleTexture(string path, string resource, TextureRegion? fallback, string extension = ".png")
        {
            path += extension;

            try
            {
                byte[] buffer;
                if (File.Exists(path))
                {
                    buffer = File.ReadAllBytes(path);
                }
                else
                {
                    if (fallback.HasValue)
                    {
                        return fallback.Value;
                    }
                    buffer = GameBase.Game.Resources.Get(resource);
                    if (buffer == null)
                    {
                        return UserInterface.BlankBox;
                    }
                }
                return GetTextureFromCacheOr(buffer, AssetLoader.LoadTexture2D);
            }
            catch (Exception)
            {
                Logger.Warning($"Failed to load: {resource}. Using default!", LogType.Runtime, false);
                return UserInterface.BlankBox;
            }
        }

        /// <summary>
        ///
        /// </summary>
        /// <param name="folder"></param>
        /// <param name="element"></param>
        /// <param name="resource"></param>
        /// <param name="rows"></param>
        /// <param name="columns"></param>
        /// <param name="extension"></param>
        /// <returns></returns>
        internal List<TextureRegion> LoadSpritesheet(string folder, string element, string resource, int rows, int columns, List<TextureRegion>? fallback = null)
        {
            try
            {
                var dir = $"{Dir}/{folder}";
                string[] files;
                lock (_directoryFilesCache)
                {
                    if (!_directoryFilesCache.TryGetValue(dir, out files))
                    {
                        files = Directory.Exists(dir) ? Directory.GetFiles(dir) : Array.Empty<string>();
                        _directoryFilesCache[dir] = files;
                    }
                }

                if (files.Length > 0)
                {
                    var regex = new Regex(SpritesheetRegex($"{element}"));

                    foreach (var f in files)
                    {
                        var match = regex.Match(Path.GetFileName(f));

                        // See if the file matches the regex.
                        if (match.Success)
                        {
                            byte[] file = File.ReadAllBytes(f);

                            // Load it up if so.
                            var texture = GetTextureFromCacheOr(file, AssetLoader.LoadTexture2D);

                            return AssetLoader.SpritesheetToRegions(texture, int.Parse(match.Groups[1].Value),
                                int.Parse(match.Groups[2].Value));
                        }

                        // Otherwise check to see if that base element (without animations) actually exists.
                        // if so, load it singularly into a list.
                        if (Path.GetFileNameWithoutExtension(f) == element)
                            return [AssetLoader.LoadTexture2DFromFile(f)];
                    }
                }

                if (fallback != null)
                {
                    return fallback;
                }

                // If we end up getting down here, that means we need to load the spritesheet from our resources.
                // if 0x0 is specified for the default, then it'll simply load the element without rowsxcolumns
                if (rows == 0 && columns == 0)
                    return [LoadSingleTexture($"{dir}/{element}", resource + ".png", null)];

                if (resource == null)
                    return [UserInterface.BlankBox];

                var buffer = GameBase.Game.Resources.Get($"{resource}@{rows}x{columns}.png");
                if (buffer == null)
                    return [UserInterface.BlankBox];

                return AssetLoader.SpritesheetToRegions(AssetLoader.LoadTexture2D(buffer), rows, columns);
            }
            catch (Exception e)
            {
                Logger.Error(e, LogType.Runtime);
                return [UserInterface.BlankBox];
            }
        }

        /// <summary>
        ///     Loads .wav sound effect files.
        /// </summary>
        /// <param name="path"></param>
        /// <param name="element"></param>
        /// <returns></returns>
        private static AudioSample LoadSoundEffect(string path, string element, string resourceFolder)
        {
            path += ".wav";

            // Load the actual file stream if it exists.
            try
            {
                if (File.Exists(path))
                    return new AudioSample(path);
            }
            catch (Exception e)
            {
                Logger.Error(e, LogType.Runtime);
            }

            // Load the default if the path doesn't exist
            return new AudioSample(GameBase.Game.Resources.Get($"Quaver.Resources/SFX/{resourceFolder}/{element}.wav"));
        }

        /// <summary>
        ///     Loads all grade texture elements
        /// </summary>
        private void LoadGradeElements()
        {
            // Load Grades
            foreach (Grade grade in Enum.GetValues(typeof(Grade)))
            {
                if (grade == Grade.None)
                    continue;

                _grades[grade] = LoadSingleTexture($"{Dir}/Grades/grade-small-{grade.ToString().ToLower()}", $"Quaver.Resources/Textures/Skins/Shared/Grades/grade-small-{grade.ToString().ToLower()}.png");
                _gradesLarge[grade] = LoadSingleTexture($"{Dir}/Grades/grade-large-{grade.ToString().ToLower()}", $"Quaver.Resources/Textures/UI/Results/grade-large-{grade.ToString().ToLower()}.png");
            }
        }

        /// <summary>
        ///     Loads all hit bubble texture elements
        /// </summary>
        private void LoadHitBubbleElements()
        {
            _hitBubbles = LoadSingleTexture($"{Dir}/HitBubbles/bubble", $"Quaver.Resources/Textures/Skins/Shared/HitBubbles/bubble.png");

            var hitBubblesFolder = $"/HitBubbles/";

            const string bubblesBackground = "bubbles-background";
            _hitBubblesBackground = LoadSpritesheet(hitBubblesFolder, bubblesBackground,
                $"Quaver.Resources/Textures/Skins/Shared/HitBubbles/bubbles-background", 0, 0);
        }

        /// <summary>
        ///     Loads judgement texture elements.
        /// </summary>
        private void LoadJudgements()
        {
            const string folder = "Judgements";

            // Load Judgements and judgement overlay
            foreach (Judgement j in Enum.GetValues(typeof(Judgement)))
            {
                if (j == Judgement.Ghost)
                    continue;

                var element = $"judge-{j.ToString().ToLower()}";
                var judgementOverlay = $"judgement-overlay-{j.ToString().ToLower()}";
                var judgementOverlayBackground = $"judgement-overlay-background-{j.ToString().ToLower()}";

                // Compatibility for old skin.
                if (!File.Exists($"{Dir}/{folder}/{judgementOverlay}.png"))
                    judgementOverlay = "judgement-overlay";

                _judgements[j] = LoadSpritesheet($"/{folder}/", element,
                    $"Quaver.Resources/Textures/Skins/Shared/Judgements/{element}", 0, 0);
                _judgementOverlay[j] = LoadSingleTexture($"{Dir}/{folder}/{judgementOverlay}",
                    $"Quaver.Resources/Textures/Skins/Shared/Judgements/judgement-overlay.png");
                _judgementOverlayBackground[j] = LoadSingleTexture($"{Dir}/{folder}/{judgementOverlayBackground}",
                    null);
            }
        }

        /// <summary>
        ///     Loads all number display skin elements.
        /// </summary>
        private void LoadNumberDisplays()
        {
            // Load Number Displays
            var numberDisplayFolder = $"{Dir}/Numbers/";
            for (var i = 0; i < 10; i++)
            {
                // Score
                var scoreElement = $"score-{i}";
                _scoreDisplayNumbers[i] = LoadSingleTexture($"{numberDisplayFolder}/{scoreElement}",
                    $"Quaver.Resources/Textures/Skins/Shared/Numbers/{scoreElement}.png");

                // Combo
                var comboElement = $"combo-{i}";
                _comboDisplayNumbers[i] = LoadSingleTexture($"{numberDisplayFolder}/{comboElement}",
                    $"Quaver.Resources/Textures/Skins/Shared/Numbers/{comboElement}.png");

                // Song Time
                var songTimeElement = $"song-time-{i}";
                _songTimeDisplayNumbers[i] = LoadSingleTexture($"{numberDisplayFolder}/{songTimeElement}",
                    $"Quaver.Resources/Textures/Skins/Shared/Numbers/{songTimeElement}.png");
            }

            const string scoreDecimal = "score-decimal";
            _scoreDisplayDecimal = LoadSingleTexture($"{numberDisplayFolder}/{scoreDecimal}", $"Quaver.Resources/Textures/Skins/Shared/Numbers/{scoreDecimal}.png");

            const string scorePercent = "score-percent";
            _scoreDisplayPercent = LoadSingleTexture($"{numberDisplayFolder}/{scorePercent}", $"Quaver.Resources/Textures/Skins/Shared/Numbers/{scorePercent}.png");

            const string songTimeColon = "song-time-colon";
            _songTimeDisplayColon = LoadSingleTexture($"{numberDisplayFolder}/{songTimeColon}", $"Quaver.Resources/Textures/Skins/Shared/Numbers/{songTimeColon}.png");

            const string songTimeMinus = "song-time-minus";
            _songTimeDisplayMinus = LoadSingleTexture($"{numberDisplayFolder}/{songTimeMinus}", $"Quaver.Resources/Textures/Skins/Shared/Numbers/{songTimeMinus}.png");
        }

        /// <summary>
        ///     Loads all pause menu elements.
        /// </summary>
        private void LoadPause()
        {
            var pauseFolder = $"{Dir}/Pause/";

            const string pauseBackground = "pause-background";
            _pauseBackground = LoadSingleTexture($"{pauseFolder}/{pauseBackground}", $"Quaver.Resources/Textures/Skins/Shared/Pause/{pauseBackground}.png");

            const string pauseContinue = "pause-continue";
            _pauseContinue = LoadSingleTexture($"{pauseFolder}/{pauseContinue}", $"Quaver.Resources/Textures/Skins/Shared/Pause/{pauseContinue}.png");

            const string pauseRetry = "pause-retry";
            _pauseRetry = LoadSingleTexture($"{pauseFolder}/{pauseRetry}", $"Quaver.Resources/Textures/Skins/Shared/Pause/{pauseRetry}.png");

            const string pauseBack = "pause-back";
            _pauseBack = LoadSingleTexture($"{pauseFolder}/{pauseBack}", $"Quaver.Resources/Textures/Skins/Shared/Pause/{pauseBack}.png");
        }

        /// <summary>
        ///     Loads all scoreboard elements.
        /// </summary>
        private void LoadScoreboard()
        {
            var scoreboardFolder = $"{Dir}/Scoreboard/";

            const string scoreboard = "scoreboard";
            _scoreboard = LoadSingleTexture($"{scoreboardFolder}/{scoreboard}", $"Quaver.Resources/Textures/Skins/Shared/Scoreboard/{scoreboard}.png");

            const string scoreboardOther = "scoreboard-other";
            _scoreboardOther = LoadSingleTexture($"{scoreboardFolder}/{scoreboardOther}", $"Quaver.Resources/Textures/Skins/Shared/Scoreboard/{scoreboardOther}.png");

            const string scoreboardRedTeam = "scoreboard-red-team";
            _scoreboardRedTeam = LoadSingleTexture($"{scoreboardFolder}/{scoreboardRedTeam}", $"Quaver.Resources/Textures/Skins/Shared/Scoreboard/{scoreboardRedTeam}.png");

            const string scoreboardRedTeamOther = "scoreboard-red-team-other";
            _scoreboardRedTeamOther = LoadSingleTexture($"{scoreboardFolder}/{scoreboardRedTeamOther}", $"Quaver.Resources/Textures/Skins/Shared/Scoreboard/{scoreboardRedTeamOther}.png");

            const string scoreboardBlueTeam = "scoreboard-blue-team";
            _scoreboardBlueTeam = LoadSingleTexture($"{scoreboardFolder}/{scoreboardBlueTeam}", $"Quaver.Resources/Textures/Skins/Shared/Scoreboard/{scoreboardBlueTeam}.png");

            const string scoreboardBlueTeamOther = "scoreboard-blue-team-other";
            _scoreboardBlueTeamOther = LoadSingleTexture($"{scoreboardFolder}/{scoreboardBlueTeamOther}", $"Quaver.Resources/Textures/Skins/Shared/Scoreboard/{scoreboardBlueTeamOther}.png");

            const string scoreboardAvatarMask = "scoreboard-avatar-mask";
            _scoreboardAvatarMask = LoadSingleTexture($"{scoreboardFolder}/{scoreboardAvatarMask}", $"Quaver.Resources/Textures/Skins/Shared/Scoreboard/{scoreboardAvatarMask}.png");
        }

        /// <summary>
        ///     Loads all health bar elements.
        /// </summary>
        private void LoadHealthBar()
        {
            var healthFolder = $"/Health/";

            const string healthBackground = "health-background";
            _healthBarBackground = LoadSpritesheet(healthFolder, healthBackground,
                $"Quaver.Resources/Textures/Skins/Shared/Health/health-background", 0, 0);

            const string healthForeground = "health-foreground";
            _healthBarForeground = LoadSpritesheet(healthFolder, healthForeground,
                $"Quaver.Resources/Textures/Skins/Shared/Health/health-foreground", 0, 0);
        }

        /// <summary>
        ///     Loads the skip animation element.
        /// </summary>
        private void LoadSkip()
        {
            var skipFolder = $"/Skip/";
            const string skip = "skip";

            _skip = LoadSpritesheet(skipFolder, skip, $"Quaver.Resources/Textures/Skins/Shared/Skip/{skip}", 0, 0);
        }

        /// <summary>
        ///     Loads combo alerts if they exist
        /// </summary>
        private void LoadComboAlert()
        {
            var comboAlertFolder = $"{Dir}/Combo/";

            const string comboAlert = "combo-alert";

            _comboAlerts = new List<Texture2D>();

            for (var i = 0; i < 100 && File.Exists($"{comboAlertFolder}/{comboAlert}-{i + 1}.png"); i++)
            {
                _comboAlerts.Add(LoadSingleTexture($"{comboAlertFolder}/{comboAlert}-{i + 1}",
                    $"Quaver.Resources/Textures/Skins/Shared/Combo/{comboAlert}-{i + 1}.png"));
            }
        }

        private void LoadMultiplayerElements()
        {
            var multiplayerFolder = $"{Dir}/Multiplayer/";
            const string battleRoyaleEliminated = "eliminated";

            _battleRoyaleEliminated = LoadSingleTexture($"{multiplayerFolder}/{battleRoyaleEliminated}"
                , $"Quaver.Resources/Textures/Skins/Shared/Multiplayer/{battleRoyaleEliminated}.png");

            const string battleRoyaleWarning = "warning";
            _battleRoyaleWarning = LoadSingleTexture($"{multiplayerFolder}/{battleRoyaleWarning}"
                , $"Quaver.Resources/Textures/Skins/Shared/Multiplayer/{battleRoyaleWarning}.png");

            var warningFolder = $"{Dir}/Warnings/";
            const string epilepsyWarning = "epilepsy-warning";
            _epilepsyWarning = LoadSingleTexture($"{warningFolder}/{epilepsyWarning}"
                , $"Quaver.Resources/Textures/UI/{epilepsyWarning}.png");

            const string warningIcon = "warning-icon";
            _epilepsyWarningIcon = LoadSingleTexture($"{warningFolder}/{warningIcon}"
                , $"Quaver.Resources/Textures/UI/{warningIcon}.png");
        }

        private void LoadBackgrounds()
        {
            _backgroundPaths = new List<string>();

            if (!UseSkinBackgrounds)
                return;

            var backgroundFolder = $"{Dir}/Backgrounds/";
            if (!Directory.Exists(backgroundFolder))
                return;

            string[] validExtensions = { ".png", ".jpg", ".jpeg" };
            var files = Directory.GetFiles(backgroundFolder);

            foreach (var f in files)
            {
                if (!validExtensions.Contains(Path.GetExtension(f).ToLower()))
                    continue;

                if (!TryGetImageDimensions(f, out var width, out var height))
                    continue;

                if (width > 2560 || height > 1440)
                    continue;

                _backgroundPaths.Add(f);
            }
        }

        private static bool TryGetImageDimensions(string path, out int width, out int height)
        {
            width = 0;
            height = 0;

            try
            {
                using (var codec = SKCodec.Create(path))
                {
                    if (codec == null)
                        return false;

                    width = codec.Info.Width;
                    height = codec.Info.Height;
                    return width > 0 && height > 0;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        ///     Loads all sound effect elements.
        /// </summary>
        public void LoadSoundEffects()
        {
            var sfxFolder = Path.Combine(Dir, "SFX").Replace("\\", "/");

            const string soundHit = "sound-hit";
            SoundHit = LoadSoundEffect($"{sfxFolder}/{soundHit}", soundHit, "Gameplay");

            const string soundHitClap = "sound-hitclap";
            SoundHitClap = LoadSoundEffect($"{sfxFolder}/{soundHitClap}", soundHitClap, "Gameplay");

            const string soundHitWhistle = "sound-hitwhistle";
            SoundHitWhistle = LoadSoundEffect($"{sfxFolder}/{soundHitWhistle}", soundHitWhistle, "Gameplay");

            const string soundHitFinish = "sound-hitfinish";
            SoundHitFinish = LoadSoundEffect($"{sfxFolder}/{soundHitFinish}", soundHitFinish, "Gameplay");

            const string soundComboBreak = "sound-combobreak";
            SoundComboBreak = LoadSoundEffect($"{sfxFolder}/{soundComboBreak}", soundComboBreak, "Gameplay");

            const string soundMineExplode = "sound-mineexplode";
            SoundMineExplode = LoadSoundEffect($"{sfxFolder}/{soundMineExplode}", soundMineExplode, "Gameplay");

            const string soundFailure = "sound-failure";
            SoundFailure = LoadSoundEffect($"{sfxFolder}/{soundFailure}", soundFailure, "Gameplay");

            const string soundRetry = "sound-retry";
            SoundRetry = LoadSoundEffect($"{sfxFolder}/{soundRetry}", soundRetry, "Gameplay");

            const string soundApplause = "sound-applause";
            SoundApplause = LoadSoundEffect($"{sfxFolder}/{soundApplause}", soundApplause, "Menu");

            const string soundScreenshot = "sound-screenshot";
            SoundScreenshot = LoadSoundEffect($"{sfxFolder}/{soundScreenshot}", soundScreenshot, "Menu");

            const string soundClick = "sound-click";
            SoundClick = LoadSoundEffect($"{sfxFolder}/{soundClick}", soundClick, "Menu");

            const string soundBack = "sound-back";
            SoundBack = LoadSoundEffect($"{sfxFolder}/{soundBack}", soundBack, "Menu");

            const string soundHover = "sound-hover";
            SoundHover = LoadSoundEffect($"{sfxFolder}/{soundHover}", soundHover, "Menu");

            const string soundSelect = "sound-select";
            if (File.Exists($"{sfxFolder}/{soundSelect}.wav"))
                SoundSelect = LoadSoundEffect($"{sfxFolder}/{soundSelect}", soundSelect, "Menu");

            const string soundComboAlert = "sound-combo-alert";
            SoundComboAlerts = new List<AudioSample>();

            for (var i = 0; i < 100 && File.Exists($"{sfxFolder}/{soundComboAlert}-{i + 1}.wav"); i++)
                SoundComboAlerts.Add(LoadSoundEffect($"{sfxFolder}/{soundComboAlert}-{i + 1}", soundComboAlert + "-" + i + 1, "Menu"));

            const string soundMenuKeyClick = "sound-menu-keyclick";
            SoundMenuKeyClick = new List<AudioSample>();

            for (var i = 0; i < 100 && File.Exists($"{sfxFolder}/{soundMenuKeyClick}-{i + 1}.wav"); i++)
                SoundMenuKeyClick.Add(LoadSoundEffect($"{sfxFolder}/{soundMenuKeyClick}-{i + 1}", soundMenuKeyClick + "-" + i + 1, "Menu"));
            Textbox.KeyClickSamples = SoundMenuKeyClick;
        }

        /// <summary>
        /// </summary>
        public void Dispose()
        {
            static void DisposeTexture(Texture2D? tex)
            {
                if (tex != null && !tex.IsDisposed)
                    tex.Dispose();
            }

            static void DisposeSample(AudioSample? sample)
            {
                if (sample != null && !sample.IsDisposed)
                    sample.Dispose();
            }

            foreach (var f in GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (f.FieldType == typeof(Texture2D))
                    DisposeTexture((Texture2D?)f.GetValue(this));
                else if (f.FieldType == typeof(AudioSample))
                    DisposeSample((AudioSample?)f.GetValue(this));
                else if (f.FieldType == typeof(Texture2D[]))
                {
                    var textureList = (Texture2D[]?)f.GetValue(this);
                    if (textureList != null)
                        textureList.ForEach(DisposeTexture);
                }
                else if (f.FieldType == typeof(List<Texture2D>))
                {
                    var textureList = (List<Texture2D>?)f.GetValue(this);
                    if (textureList != null)
                        textureList.ForEach(DisposeTexture);
                }
                else if (f.FieldType == typeof(List<AudioSample>))
                {
                    var sampleList = (List<AudioSample>?)f.GetValue(this);
                    if (sampleList != null)
                        sampleList.ForEach(DisposeSample);
                }
            }

            foreach (var mode in Keys.LoadedValues)
            {
                foreach (var p in mode.GetType().GetProperties(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                {
                    if (p.PropertyType != typeof(Texture2D))
                        continue;

                    DisposeTexture((Texture2D?)p.GetValue(mode));
                }
            }
        }

        public static List<string> GetSkins()
        {

            var options = new List<string> { "Default Skin" };

            if (ConfigManager.SkinDirectory == null)
                return options;

            var skins = new List<string>();

            var skinDirectories = Directory.GetDirectories(ConfigManager.SkinDirectory.Value);

            var dirs = skinDirectories.Select(dir => new DirectoryInfo(dir).Name);
            skins.AddRange(dirs.ToList());

            var workshopDirectories = Directory.GetDirectories(ConfigManager.SteamWorkshopDirectory.Value);

            var workshopList = new List<string>();

            foreach (var directory in workshopDirectories)
            {
                if (File.Exists($"{directory}/skin.ini"))
                {
                    try
                    {
                        var data = new IniFileParser.IniFileParser(new ConcatenateDuplicatedKeysIniDataParser())
                            .ReadFile($"{directory}/skin.ini")["General"];
                        if (data["Name"] != null)
                            workshopList.Add($"{data["Name"]} <{new DirectoryInfo(directory).Name}>");
                    }
                    catch (ParsingException e)
                    {
                        Logger.Error($"Workshop skin at {directory} has an invalid skin.ini: {e}", LogType.Runtime);
                        NotificationManager.Show(NotificationLevel.Error,
                            $"Could not load workshop skin {new DirectoryInfo(directory).Name} because it contains errors!");
                        workshopList.Add($"Unknown <{new DirectoryInfo(directory).Name}>");
                    }
                }
                else if (File.Exists($"{directory}/skin.yml"))
                {
                    var directoryName = new DirectoryInfo(directory).Name;
                    workshopList.Add($"{directoryName} <{directoryName}>");
                }
            }

            workshopList.Sort();
            skins.AddRange(workshopList);

            skins.Sort();
            options.AddRange(skins);
            return options;
        }
    }

    /// <summary>
    ///     Lazily loads <see cref="SkinKeys"/> per <see cref="GameMode"/> on first access so boot
    ///     doesn't load every key mode upfront.
    /// </summary>
    internal sealed class SkinKeysCollection : IReadOnlyDictionary<GameMode, SkinKeys>
    {
        private readonly SkinStore _store;
        private readonly Dictionary<GameMode, SkinKeys> _loaded = new();
        private readonly object _lock = new();

        public SkinKeysCollection(SkinStore store) => _store = store;

        public SkinKeys this[GameMode mode] => GetOrLoad(mode);

        public IEnumerable<GameMode> Keys
        {
            get
            {
                yield return 0;
                foreach (var mode in ModeHelper.AllModes)
                    yield return mode;
            }
        }

        public IEnumerable<SkinKeys> Values => Keys.Select(GetOrLoad);

        public IReadOnlyCollection<SkinKeys> LoadedValues
        {
            get
            {
                lock (_lock)
                    return _loaded.Values.ToArray();
            }
        }

        public int Count => ModeHelper.MaxKeyCount + 1;

        public bool ContainsKey(GameMode key) => key == 0 || Enum.IsDefined(typeof(GameMode), key);

        public bool TryGetValue(GameMode key, out SkinKeys value)
        {
            if (!ContainsKey(key))
            {
                value = null!;
                return false;
            }

            value = GetOrLoad(key);
            return true;
        }

        public SkinKeys? GetValueOrDefault(GameMode key, SkinKeys? defaultValue = null) =>
            TryGetValue(key, out var value) ? value : defaultValue;

        public IEnumerator<KeyValuePair<GameMode, SkinKeys>> GetEnumerator()
        {
            foreach (var mode in Keys)
                yield return new KeyValuePair<GameMode, SkinKeys>(mode, GetOrLoad(mode));
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private SkinKeys GetOrLoad(GameMode mode)
        {
            lock (_lock)
            {
                if (_loaded.TryGetValue(mode, out var existing))
                    return existing;

                SkinKeys? fallback = null;
                if (mode != 0)
                {
                    if (!_loaded.TryGetValue(0, out fallback))
                    {
                        fallback = _store.LoadKeysMode(0, null);
                        _loaded[0] = fallback;
                    }
                }

                var skinKeys = _store.LoadKeysMode(mode, fallback);
                _loaded[mode] = skinKeys;
                return skinKeys;
            }
        }
    }

    /// <summary>
    /// Which types of skin elements to load.
    /// </summary>
    [Flags]
    public enum UniversalSkinElementsLoadFlags
    {
        // IMPORTANT:
        // If adding a new flag remember to include it in 'All'

        None = 0,
        Grade = 1 << 0,
        HitBubble = 1 << 1,
        Judgements = 1 << 2,
        NumberDisplays = 1 << 3,
        Pause = 1 << 4,
        Scoreboard = 1 << 5,
        HealthBar = 1 << 6,
        Skip = 1 << 7,
        ComboAlert = 1 << 8,
        MultiplayerElements = 1 << 9,
        Backgrounds = 1 << 10,
        SoundEffects = 1 << 11,
    
        All = Grade | HitBubble | Judgements | NumberDisplays | Pause | Scoreboard | 
              HealthBar | Skip | ComboAlert | MultiplayerElements | Backgrounds | SoundEffects
    }
}
