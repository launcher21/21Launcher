using Android.Widget;

namespace Launcher21
{
    /// <summary>
    /// Eigene Media-Seite für Spotify-Playlists (zwischen Radio und TV).
    /// Nutzt Layout und Basislogik von <see cref="MediaRadio"/>, steuert aber den <see cref="SpotifyPlayer"/>.
    /// </summary>
    public class MediaSpotify : MediaRadio
    {
        private const int SpotifyOptimisticGuardMs = 5000;

        private DateTime _spotifyOptimisticPlayTime = DateTime.MinValue;

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public MediaSpotify() { }

        public MediaSpotify(ModuleParentPageInfo parentPage, bool favoritesPrefered = false, AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.single)
            : base(parentPage, favoritesPrefered, frameStyle)
        {
        }

        /// <summary>True, if the Spotify page should be shown for the given media settings.</summary>
        public static bool IsAvailable(SimpleStorage mediaSettings)
        {
            SimpleStorage storageUserSettings = new SimpleStorage("UserSettings");
            return mediaSettings.Get("MediaSpotify", false) && storageUserSettings.Get("MediaSpotifyConnected", false);
        }

        /// <summary>Liefert die Tab-Reihenfolge; fehlt Spotify (Id 4), wird es hinter Radio (Id 1) eingefügt.</summary>
        public static List<string> GetFunctionsOrder(SimpleStorage mediaSettings)
        {
            var order = mediaSettings.Get("FunctionsOrder", "1,4,2,3").Split(',').ToList();
            if (!order.Contains("4"))
            {
                var radioIndex = order.IndexOf("1");
                order.Insert(radioIndex >= 0 ? radioIndex + 1 : order.Count, "4");
            }
            return order;
        }

        protected override MediaCategory PageSource => MediaCategory.Spotify;

        protected override string PlayingStationStorageKey => "SpotifyPlayingStationID";

        protected override MediaView ViewType => MediaView.Spotify;

        protected override List<MediaCategory> GetSourceList() => [MediaCategory.Spotify];

        protected override int GetActiveStationID() =>
            SpotifyPlayer.SpotifyConnected && SpotifyPlayer.PlayingStationID > 0 && SpotifyPlayer.PlayerCurrentStatus != MediaPlayerStatus.stopped
                ? SpotifyPlayer.PlayingStationID
                : -1;

        protected override bool IsSourcePlaying() =>
            SpotifyPlayer.SpotifyConnected && SpotifyPlayer.PlayerCurrentStatus == MediaPlayerStatus.playing;

        protected override bool IsStationPlaying(int stationID) =>
            SpotifyPlayer.SpotifyConnected &&
            SpotifyPlayer.PlayingStationID == stationID &&
            SpotifyPlayer.PlayerCurrentStatus != MediaPlayerStatus.stopped;

        protected override void SubscribeToEvents()
        {
            base.SubscribeToEvents();
            SpotifyPlayer.StatusChanged -= PlayerStatusChanged;
            SpotifyPlayer.StatusChanged += PlayerStatusChanged;
        }

        protected override void UnsubscribeFromEvents()
        {
            base.UnsubscribeFromEvents();
            SpotifyPlayer.StatusChanged -= PlayerStatusChanged;
        }

        protected override void InitMediaControl()
        {
            base.InitMediaControl();
            SetShuffleButton(SpotifyPlayer.ShuffleMode);
        }

        protected override bool? PauseResume()
        {
            if (SpotifyPlayer.SpotifyConnected && SpotifyPlayer.PlayingStationID > 0)
            {
                _spotifyOptimisticPlayTime = DateTime.MinValue;
                bool willPlay = SpotifyPlayer.PlayerCurrentStatus is not (MediaPlayerStatus.playing or MediaPlayerStatus.loading);
                SpotifyPlayer.PlayPause();
                return willPlay;
            }
            return null;
        }

        protected override void UpdateStopShuffleButton(MPlayerStatus state)
        {
            if (state.Source == MediaCategory.Spotify)
            {
                SetShuffleButton(state.ShuffleOn);
            }
        }

        protected override bool IgnoreStoppedEvent(MPlayerStatus state)
        {
            // RelaxVideo and Spotify coexist — ignore Video events when Spotify is playing
            if (state.Source == MediaCategory.Video &&
                SpotifyPlayer.PlayerCurrentStatus is MediaPlayerStatus.playing or MediaPlayerStatus.loading)
                return true;

            // Guard: Keep optimistic play state until next Spotify poll confirms actual status
            // Covers Spotify stale events, Radio stop events, and MPlayer.Stop() None events
            // when switching from Radio to Spotify (MPlayer.Stop sets Source = None)
            return state.Source is MediaCategory.Spotify or MediaCategory.Radio or MediaCategory.None &&
                   IsOptimisticGuardActive();
        }

        protected override bool IgnorePausedEvent(MPlayerStatus state) =>
            state.Source == MediaCategory.Spotify && IsOptimisticGuardActive();

        protected override bool IgnoreForeignPlayingEvent(MPlayerStatus state) =>
            // RelaxVideo and Spotify coexist — ignore Video events when Spotify is playing
            state.Source == MediaCategory.Video &&
            SpotifyPlayer.PlayerCurrentStatus is MediaPlayerStatus.playing or MediaPlayerStatus.loading;

        protected override void OnSourcePlayingConfirmed()
        {
            // Clear optimistic guard — Spotify confirmed playing
            _spotifyOptimisticPlayTime = DateTime.MinValue;
        }

        protected override bool ReloadAfterDataSet()
        {
            if (!DataPoolMedia.SpotifyPlaylistsAdded) return false;

            DataPoolMedia.SpotifyPlaylistsAdded = false;
            _isPlaylistSet = false;
            DataAdapter?.DataLoad(false, true);
            return true;
        }

        protected override void ShowTrackInformation(MPlayerStatus state)
        {
            SetPlayingTrackInformation(state.TrackLabel, state.TrackArtist, state.TrackImageLink);
        }

        protected override void OnStopButtonPressed()
        {
            if (!(SpotifyPlayer.SpotifyConnected && SpotifyPlayer.PlayingStationID > 0)) return;

            SpotifyPlayer.ShuffleToggle();
            // Set Neo style after touch-up cycle completes so NeoButtonTouchEvent doesn't reset it
            var stopButton = RootView?.FindViewById<NeoRectView>(Resource.Id.rectButtonMediaControlStop);
            stopButton?.PostDelayed(() =>
            {
                stopButton.Inset = SpotifyPlayer.ShuffleMode;
                stopButton.Tag = SpotifyPlayer.ShuffleMode ? "1" : "0";
            }, 150);
        }

        private static bool IsSpotifySessionActive() =>
            SpotifyPlayer.SpotifyConnected &&
            (SpotifyPlayer.PlayingStationID > 0 || SpotifyPlayer.PlayerCurrentStatus != MediaPlayerStatus.stopped);

        protected override void PlayPreviousStation()
        {
            if (IsSpotifySessionActive())
            {
                SpotifyPlayer.PlayPrevious();
            }
            else
            {
                base.PlayPreviousStation();
            }
        }

        protected override void PlayNextStation()
        {
            if (IsSpotifySessionActive())
            {
                SpotifyPlayer.PlayNext();
            }
            else
            {
                base.PlayNextStation();
            }
        }

        protected override bool StartStation(MediaStation Station)
        {
            try
            {
                // Optimistic UI: immediately show playing state; next Spotify poll will confirm
                _spotifyOptimisticPlayTime = DateTime.Now;
                RunOnUiThread(() =>
                {
                    ShowLoadingIndicator();
                    SetPlayIcon(Resource.Drawable.MediaPause);
                    SetPlayButtonPressed(true);
                    SetShuffleButton(SpotifyPlayer.ShuffleMode);
                });

                // Update adapter + info immediately
                DataAdapter?.SetPlayingStation(Station.ID);
                SetPlayingStationInformation(Station);
                SetPlayingStation(Station);

                // Stop any currently playing Spotify playlist BEFORE starting a new one
                if (SpotifyPlayer.SpotifyConnected && SpotifyPlayer.PlayingStationID > 0)
                {
                    SpotifyPlayer.Stop(sendEvent: false); // Stop without event to avoid double-notification
                }

                // Stop MPlayer (e.g. radio) so Spotify monitoring can activate — but NOT Video (coexists with Spotify)
                if (MPlayer.PlayerCurrentStatus != MediaPlayerStatus.stopped &&
                    MPlayer.PlayingSource is not MediaCategory.Video)
                {
                    MPlayer.Stop();
                }

                // Enable Spotify status monitoring (polling requires MPlayer stopped)
                SpotifyPlayer.StatusMonitoringEnDisable(true);

                SpotifyPlayer.PlayPlayList(Station);
                return true;
            }
            catch (Exception ex)
            {
                LogError("StartStation", ex);
                RunOnUiThread(() => HideLoadingIndicator());
                return false;
            }
        }

        protected override void StopPlayer()
        {
            _spotifyOptimisticPlayTime = DateTime.MinValue;

            if (SpotifyPlayer.SpotifyConnected && SpotifyPlayer.PlayingStationID > 0)
            {
                SpotifyPlayer.Stop();
            }
        }

        private bool IsOptimisticGuardActive() =>
            (DateTime.Now - _spotifyOptimisticPlayTime).TotalMilliseconds < SpotifyOptimisticGuardMs;

        private void SetShuffleButton(bool shuffleOn)
        {
            var stopShuffleImg = RootView?.FindViewById<ImageView>(Resource.Id.imageViewMediaControlStop);
            if (stopShuffleImg is null) return;

            stopShuffleImg.SetImageResource(Resource.Drawable.MediaShuffle);
            stopShuffleImg.Tag = shuffleOn ? "coloraccent" : "colorforeground";
            AppLayout.SetImageViewStyle(stopShuffleImg);

            var stopBtn = RootView?.FindViewById<NeoRectView>(Resource.Id.rectButtonMediaControlStop);
            if (stopBtn is not null)
            {
                stopBtn.Inset = shuffleOn;
                stopBtn.Tag = shuffleOn ? "1" : "0";
            }
        }

        private void SetPlayingTrackInformation(string trackLabel, string trackSubLabel, string iconLink)
        {
            var view = RootView;
            if (view is null) return;

            try
            {
                var titleView = view.FindViewById<TextView>(Resource.Id.textViewMediaControlPlayingItemTitle)!;
                var subTitleView = view.FindViewById<TextView>(Resource.Id.textViewMediaControlPlayingItemSubTitle)!;

                if (trackSubLabel != "")
                {
                    titleView.SetMaxLines(2);
                    subTitleView.Visibility = Android.Views.ViewStates.Visible;
                    subTitleView.Text = trackSubLabel;
                }
                else
                {
                    subTitleView.Visibility = Android.Views.ViewStates.Gone;
                    titleView.SetMaxLines(3);
                }
                titleView.Text = trackLabel;

                var icon = view.FindViewById<ImageView>(Resource.Id.imageViewMediaControlPlayingItem)!;
                if (iconLink.Length > 4 && iconLink[..4].ToLower() == "http")
                {
                    Launcher21.Helpers.GlideImageLoader.LoadImage(icon, iconLink,
                        icon.Width > 0 ? icon.Width : 256,
                        icon.Height > 0 ? icon.Height : 256);
                }
                else
                {
                    icon.SetImageResource(Resource.Drawable.FABSpotify);
                }
                CheckSystemAudioVolume();
            }
            catch (Exception ex)
            {
                LogError("SetPlayingTrackInformation", ex);
            }
        }
    }
}
