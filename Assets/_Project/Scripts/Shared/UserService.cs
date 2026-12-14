using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Spiro.Shared
{
    public enum FusionTutorialMainState
    {
        NotShow = 0,
        ReadyToShow = 1,
        Done = 2,
    }

    public enum WalkingTutorialState
    {
        NotShow = 0,
        ReadyToShow = 1,
        Done = 2,
    }

    public enum StarCoreTutorialState
    {
        NotShow = 0,
        ReadyToShow = 1,
        Done = 2,
    }

    public enum KcalTutorialState
    {
        NotShow = 0,
        ReadyToShow = 1,
        Done = 2,
    }

    public enum FusionTutorialSubState
    {
        ReadyToShowHome = 0,
        ReadyToShowInventory = 1,
        ReadyToShowFusion = 2,
        Done = 3,
    }
    
    // Fine-grained step within the Tutorial V2 (first-premium) flow. Values mirror the panel order
    // in TutorialV2Popup (Introduce → ToWaitFinish → EndSession), so the int value equals the
    // popup's panel index; Done == the panel count (the finish condition). This is UI-only progress —
    // the completion flag the main boot flow reads is the "TutorialV2_Completed" PlayerPrefs key.
    public enum TutorialV2SubState
    {
        Introduce    = 0, // intro dialogue (meditation timer paused until this is finished)
        ToPremiumMediate = 1, // meditation running, waiting for the session to finish (taps ignored)
        EndSession   = 2, // end-of-session dialogue
        Done         = 3, // terminal — V2 complete
    }

    public enum TutorialMainState
    {
        Tutorial1 = 0,
        Tutorial2 = 1,
        Done = 2,
    }
    
    public enum TutorialSubState
    {
        HomePanel1,
        ToInventory,
        InventoryPanel1,
        ToFishTankSelect,
        ToDecorate,
        ToManage1,
        ToSelectDecor,
        ToDropDecor,
        ToChoosePedestal,
        ToManage2,
        ToSelectFishTab,
        ToSelectFish,
        ToDropFish,
        ToBack,
        ToHome,
        HomePanel2,
        ToPlay,
        MeditatePanel,
        ToMeditate,
        ToFinishMeditate,
        RewardPanel,
        Done
    }
    
    
    public class UserService
    {
        public static UserService Instance { get; private set; }

        // ── State ─────────────────────────────────────────────────────────────────
        private string _guestName;
        private string _clientSecret;
        private string _userName;
        private string _googleJwt;
        private string _googleId;
        private string _googleEmail;
        private string _appleIdentityToken;
        private string _appleId;
        private string _appleEmail;
        private string _appleFullName;
        private bool   _isPremium;
        private bool   _hasActiveSubs;
        private FusionTutorialMainState _fusionTutorialMainState;
        private FusionTutorialSubState _fusionTutorialSubState;
        private TutorialMainState _tutorialMainState;
        private TutorialV2SubState _tutorialV2SubState;
        private FtueV3SubState _ftueV3SubState;
        private FtueV4SubState _ftueV4SubState;
        private TutorialSubState _tutorialSubState;
        private WalkingTutorialState _walkingTutorialState;
        private StarCoreTutorialState _starCoreTutorialState;
        private KcalTutorialState _kcalTutorialState;
        public bool PendingInventoryReset { get; private set; }

        /// <summary>True only when the last push_tutorial attempt failed and the current tutorial
        /// state is still unsynced. Gates the PendingSyncCoordinator flush so it only retries a real,
        /// known-failed push (safe to resend as-is since it always sends the full current tutorial
        /// state, not a delta). Mirrored to <see cref="TutorialSaveData.hasPendingPush"/> so the
        /// retry survives the app being killed.</summary>
        private bool _hasPendingPush;

        /// <summary>Set the pending flag and persist it, so a failed push is still known about after
        /// a restart. Skips the write when the value hasn't changed — this runs on every successful
        /// push, and the common case is false → false.</summary>
        private void SetPendingPush(bool pending)
        {
            _hasPendingPush = pending;
            var d = SaveManager.Get<TutorialSaveData>();
            if (d.hasPendingPush == pending) return;
            d.hasPendingPush = pending;
            SaveManager.Save(d);
        }

        public UserService()
        {
            Instance = this;
            PendingSyncCoordinator.Register(() => _hasPendingPush ? PushTutorialToServerAsync() : Task.CompletedTask);
        }

        /// <summary>Pushes the full current tutorial state (main/fusion/walking/starCore) to the
        /// server, tracking success/failure in <see cref="_hasPendingPush"/>. Single entry point for
        /// every tutorial push — the four TutorialState property setters and the post-login-restore
        /// call sites in ChooseLoginPopup all route through this instead of calling
        /// ServerApiCall.PushTutorialAsync directly, so a failed push is retried the moment any push
        /// in the app succeeds (see PendingSyncCoordinator).</summary>
        public void PushTutorialToServer()
        {
            _ = PushTutorialToServerAsync();
        }

        private async Task PushTutorialToServerAsync()
        {
            if (ServerApiCall.Instance == null) return;
            var resp = await ServerApiCall.Instance.PushTutorialAsync(
                (int)_tutorialMainState, (int)_fusionTutorialMainState,
                (int)_walkingTutorialState, (int)_starCoreTutorialState, (int)_kcalTutorialState);
            SetPendingPush(!resp.Success);
        }

        public async UniTask InitAsync()
        {
            LoadFromPrefs();
        }

        // ── Initialisation ────────────────────────────────────────────────────────

        private void LoadFromPrefs()
        {
            var credentials = SaveManager.Get<UserCredentialsSaveData>();
            _guestName          = credentials.guestName;
            _clientSecret       = credentials.clientSecret;
            _userName           = credentials.userName;
            _googleJwt          = credentials.googleJwt;
            _googleId           = credentials.googleId;
            _googleEmail        = credentials.googleEmail;
            _appleIdentityToken = credentials.appleIdentityToken;
            _appleId            = credentials.appleId;
            _appleEmail         = credentials.appleEmail;
            _appleFullName      = credentials.appleFullName;

            var subscription = SaveManager.Get<SubscriptionSaveData>();
            _isPremium     = subscription.isPremium;
            _hasActiveSubs = subscription.hasActiveSubs;

            var tutorial = SaveManager.Get<TutorialSaveData>();
            _fusionTutorialMainState = tutorial.fusionMainState;
            _fusionTutorialSubState  = tutorial.fusionSubState;
            _tutorialMainState       = tutorial.mainState;
            _tutorialSubState        = tutorial.subState;
            _tutorialV2SubState      = tutorial.v2SubState;
            _ftueV3SubState          = tutorial.v3SubState;
            _ftueV4SubState          = tutorial.v4SubState;
            _walkingTutorialState    = tutorial.walkingState;
            _starCoreTutorialState   = tutorial.starCoreState;
            _kcalTutorialState       = tutorial.kcalState;

            // Fallback logic for old users: if old tutorial is in progress or done, skip V2 by marking
            // the V2 substep terminal, so premium tap tracking (RegisterPremiumTap, which no-ops at
            // >= Done) never mis-attributes an old user's free-tutorial taps to V2.
            if (_tutorialMainState > TutorialMainState.Tutorial1 || _tutorialSubState > TutorialSubState.HomePanel1)
            {
                _tutorialV2SubState = TutorialV2SubState.Done;
                // Same reasoning for the ftue_v3 flow: an old user who is past the start of the legacy
                // tutorial never runs ftue_v3, so pin the v3 substep terminal rather than leaving it at
                // Introduce (0). Same for ftue_v4.
                _ftueV3SubState = FtueV3SubState.Done;
                _ftueV4SubState = FtueV4SubState.Done;
            }
            // A push that failed in a previous run left this set. PendingSyncCoordinator retries it
            // once login succeeds (ServerApiCall.RunLogin notifies it) — nothing is pushed here,
            // since ServerApiCall doesn't even exist yet this early in boot.
            _hasPendingPush = tutorial.hasPendingPush;

            // Fusion Tutorial
            // NOTE: assign the private backing fields directly, not the public properties —
            // those setters persist + flush + push to the server, which would turn a plain
            // load into an unwanted write/network call on every app boot (see docs/save_system.md).
            if (FusionTutorialMainState == FusionTutorialMainState.ReadyToShow)
            {
                // Reset
                _fusionTutorialSubState = FusionTutorialSubState.ReadyToShowHome;
            }
            else if (FusionTutorialMainState == FusionTutorialMainState.Done)
            {
                _fusionTutorialSubState = FusionTutorialSubState.Done;
            }

            // Tutorial
            if (TutorialMainState == TutorialMainState.Tutorial1)
            {
                // Reset
                _tutorialSubState = TutorialSubState.HomePanel1;
                PendingInventoryReset = true;
            }
            else if (TutorialMainState == TutorialMainState.Tutorial2)
            {
                _tutorialSubState = TutorialSubState.HomePanel2;
            }
            else if (TutorialMainState == TutorialMainState.Done)
            {
                _tutorialSubState = TutorialSubState.Done;
            }

            if (string.IsNullOrEmpty(_guestName))    _guestName    = null;
            if (string.IsNullOrEmpty(_clientSecret)) _clientSecret = null;
            if (string.IsNullOrEmpty(_userName))     _userName     = null;
            if (string.IsNullOrEmpty(_googleJwt))    _googleJwt    = null;
            if (string.IsNullOrEmpty(_googleId))     _googleId     = null;
            if (string.IsNullOrEmpty(_googleEmail))  _googleEmail  = null;
            if (string.IsNullOrEmpty(_appleIdentityToken)) _appleIdentityToken = null;
            if (string.IsNullOrEmpty(_appleId))            _appleId            = null;
            if (string.IsNullOrEmpty(_appleEmail))         _appleEmail         = null;
            if (string.IsNullOrEmpty(_appleFullName))      _appleFullName      = null;

            LogManager.Log($"[UserService] Loaded – " +
                           $"guestName={_guestName}, " +
                           $"userName={_userName}, " +
                           $"hasClientSecret={!string.IsNullOrEmpty(_clientSecret)}, " +
                           $"hasGoogleId={!string.IsNullOrEmpty(_googleId)}, " +
                           $"hasGoogleEmail={!string.IsNullOrEmpty(_googleEmail)}, " +
                           $"hasGoogleJwt={!string.IsNullOrEmpty(_googleJwt)}, " +
                           $"isPremium={_isPremium}, " +
                           $"hasActiveSubs={_hasActiveSubs}, " +
                           $"fusionTutorialMainState={_fusionTutorialMainState}" +
                           $"fusionTutorialSubState={_fusionTutorialSubState}" +
                           $"tutorialMainState={_tutorialMainState}" +
                           $"tutorialSubState={_tutorialSubState}"
                           );
        }

        /// <summary>
        /// Create a new guest account (generates a UUID-based guest name).
        /// Call once at first launch if no user info is stored.
        /// Mirrors: userService.createGuestAccount()
        /// </summary>
        public void CreateGuestAccount()
        {
            if (!string.IsNullOrEmpty(_guestName))
            {
                LogManager.Log("[UserService] Guest account already exists.");
                return;
            }

            _guestName = "guest_" + System.Guid.NewGuid().ToString("N");
            _userName  = _guestName;

            var d = SaveManager.Get<UserCredentialsSaveData>();
            d.guestName = _guestName;
            d.userName  = _userName;
            SaveManager.Save(d);
            SaveManager.Flush();

            LogManager.Log($"[UserService] Created new guest account: {_guestName}");
        }

        // ── Credential management ─────────────────────────────────────────────────

        /// <summary>
        /// Persist credentials received after successful server registration.
        /// Mirrors: userService.saveCredentials(guestName, clientSecret, userName?)
        /// </summary>
        public void SaveCredentials(string guestName, string clientSecret, string userName = null)
        {
            _guestName    = guestName;
            _clientSecret = clientSecret;
            _userName     = userName ?? guestName;

            var d = SaveManager.Get<UserCredentialsSaveData>();
            d.guestName    = _guestName;
            d.clientSecret = _clientSecret;
            d.userName     = _userName;
            SaveManager.Save(d);
            SaveManager.Flush();

            LogManager.Log("[UserService] Credentials saved.");
            EventManager.Instance.Emit(EventKey.UserLogin);
        }

        /// <summary>
        /// Persist credentials received after Google login.
        /// Mirrors: userService.saveGoogleCredentials(guestName, clientSecret, userName)
        ///
        /// Some Google operations (e.g. "link" when the client already holds valid
        /// credentials) intentionally omit guestName/clientSecret/userName from the
        /// response since nothing changed server-side. Treat a blank field as "no
        /// change" rather than overwriting a valid local value with an empty one.
        /// </summary>
        public void SaveGoogleCredentials(string guestName, string clientSecret, string userName)
        {
            _guestName    = string.IsNullOrEmpty(guestName)    ? _guestName    : guestName;
            _clientSecret = string.IsNullOrEmpty(clientSecret) ? _clientSecret : clientSecret;
            _userName     = string.IsNullOrEmpty(userName)     ? _userName     : userName;

            var d = SaveManager.Get<UserCredentialsSaveData>();
            d.guestName     = _guestName    ?? "";
            d.clientSecret  = _clientSecret ?? "";
            d.userName      = _userName     ?? "";
            d.googleLinked  = true;
            SaveManager.Save(d);
            SaveManager.Flush();

            LogManager.Log($"[UserService] Google credentials saved – " +
                           $"guestName={(string.IsNullOrEmpty(_guestName) ? "<empty>" : _guestName)}, " +
                           $"userName={(string.IsNullOrEmpty(_userName) ? "<empty>" : _userName)}, " +
                           $"hasClientSecret={!string.IsNullOrEmpty(_clientSecret)}");
            EventManager.Instance.Emit(EventKey.UserLogin);
        }

        /// <summary>Update Google-linked status.</summary>
        public void SetGoogleLinked(bool linked)
        {
            var d = SaveManager.Get<UserCredentialsSaveData>();
            d.googleLinked = linked;
            SaveManager.Save(d);
            SaveManager.Flush();
        }

        /// <summary>
        /// Persist the Google id/email/JWT obtained after login/link/force-login,
        /// so a later unlink can reuse them without a fresh Google sign-in.
        /// </summary>
        public void SaveGoogleAuthInfo(string googleId, string email, string jwt)
        {
            _googleId    = googleId;
            _googleEmail = email;
            _googleJwt   = jwt;
            var d = SaveManager.Get<UserCredentialsSaveData>();
            d.googleId    = _googleId    ?? "";
            d.googleEmail = _googleEmail ?? "";
            d.googleJwt   = _googleJwt   ?? "";
            SaveManager.Save(d);
            SaveManager.Flush();

            LogManager.Log($"[UserService] Google auth info saved – " +
                           $"googleId={(string.IsNullOrEmpty(googleId) ? "<empty>" : googleId)}, " +
                           $"email={(string.IsNullOrEmpty(email) ? "<empty>" : email)}, " +
                           $"hasJwt={!string.IsNullOrEmpty(jwt)}");
        }

        /// <summary>Clear the stored Google id/email/JWT (e.g. after a successful unlink).</summary>
        public void ClearGoogleAuthInfo()
        {
            _googleId    = null;
            _googleEmail = null;
            _googleJwt   = null;
            var d = SaveManager.Get<UserCredentialsSaveData>();
            d.googleId    = null;
            d.googleEmail = null;
            d.googleJwt   = null;
            SaveManager.Save(d);
            SaveManager.Flush();
            LogManager.Log("[UserService] Google auth info cleared.");
        }

        /// <summary>
        /// Persist credentials received after Apple login. Mirrors SaveGoogleCredentials —
        /// a blank incoming field means "no change" rather than overwriting a valid local value.
        /// </summary>
        public void SaveAppleCredentials(string guestName, string clientSecret, string userName)
        {
            _guestName    = string.IsNullOrEmpty(guestName)    ? _guestName    : guestName;
            _clientSecret = string.IsNullOrEmpty(clientSecret) ? _clientSecret : clientSecret;
            _userName     = string.IsNullOrEmpty(userName)     ? _userName     : userName;

            var d = SaveManager.Get<UserCredentialsSaveData>();
            d.guestName    = _guestName    ?? "";
            d.clientSecret = _clientSecret ?? "";
            d.userName     = _userName     ?? "";
            d.appleLinked  = true;
            SaveManager.Save(d);
            SaveManager.Flush();

            LogManager.Log($"[UserService] Apple credentials saved – " +
                           $"guestName={(string.IsNullOrEmpty(_guestName) ? "<empty>" : _guestName)}, " +
                           $"userName={(string.IsNullOrEmpty(_userName) ? "<empty>" : _userName)}, " +
                           $"hasClientSecret={!string.IsNullOrEmpty(_clientSecret)}");
            EventManager.Instance.Emit(EventKey.UserLogin);
        }

        /// <summary>Update Apple-linked status.</summary>
        public void SetAppleLinked(bool linked)
        {
            var d = SaveManager.Get<UserCredentialsSaveData>();
            d.appleLinked = linked;
            SaveManager.Save(d);
            SaveManager.Flush();
        }

        /// <summary>
        /// Persist the Apple id/identityToken obtained after login/link/force-login, so a
        /// later unlink can reuse them without a fresh native sign-in. Unlike Google,
        /// Apple only returns email/fullName on the FIRST authorization for a given Apple
        /// ID + app pair — every later call passes null/empty for them, so (as a second
        /// line of defense beyond AppleLoginService's own in-memory cache) a blank value
        /// here never overwrites a previously-known email/fullName.
        /// </summary>
        public void SaveAppleAuthInfo(string appleId, string email, string identityToken, string fullName = null)
        {
            _appleId            = appleId;
            _appleEmail         = string.IsNullOrEmpty(email)    ? _appleEmail    : email;
            _appleIdentityToken = identityToken;
            _appleFullName      = string.IsNullOrEmpty(fullName) ? _appleFullName : fullName;

            var d = SaveManager.Get<UserCredentialsSaveData>();
            d.appleId            = _appleId            ?? "";
            d.appleEmail         = _appleEmail         ?? "";
            d.appleIdentityToken = _appleIdentityToken ?? "";
            d.appleFullName      = _appleFullName      ?? "";
            SaveManager.Save(d);
            SaveManager.Flush();

            LogManager.Log($"[UserService] Apple auth info saved – " +
                           $"appleId={(string.IsNullOrEmpty(_appleId) ? "<empty>" : _appleId)}, " +
                           $"email={(string.IsNullOrEmpty(_appleEmail) ? "<empty>" : _appleEmail)}, " +
                           $"hasIdentityToken={!string.IsNullOrEmpty(_appleIdentityToken)}");
        }

        /// <summary>Clear the stored Apple id/email/identityToken/fullName (e.g. after a successful unlink).</summary>
        public void ClearAppleAuthInfo()
        {
            _appleId            = null;
            _appleEmail         = null;
            _appleIdentityToken = null;
            _appleFullName      = null;
            var d = SaveManager.Get<UserCredentialsSaveData>();
            d.appleId            = null;
            d.appleEmail         = null;
            d.appleIdentityToken = null;
            d.appleFullName      = null;
            SaveManager.Save(d);
            SaveManager.Flush();
            LogManager.Log("[UserService] Apple auth info cleared.");
        }

        /// <summary>Update the user's display name.</summary>
        public void SetUserName(string name)
        {
            _userName = name;
            var d = SaveManager.Get<UserCredentialsSaveData>();
            d.userName = _userName;
            SaveManager.Save(d);
            SaveManager.Flush();
        }

        // ── Accessors ─────────────────────────────────────────────────────────────

        public string GetGuestName()      => _guestName;
        public string GetClientSecret()   => _clientSecret;
        public string GetUserName()       => _userName;
        public bool   GetIsPremium()      => _isPremium;
        public bool   GetHasActiveSubs()  => _hasActiveSubs;
        public bool   IsSubscribed()      => _isPremium || _hasActiveSubs;
        public bool   IsAuthenticated()   => !string.IsNullOrEmpty(_clientSecret);
        public bool   IsGoogleLinked()    => SaveManager.Get<UserCredentialsSaveData>().googleLinked;
        public string GetGoogleJwt()      => _googleJwt;
        public string GetGoogleId()       => _googleId;
        public string GetGoogleEmail()    => _googleEmail;
        public bool   IsAppleLinked()        => SaveManager.Get<UserCredentialsSaveData>().appleLinked;
        public string GetAppleIdentityToken() => _appleIdentityToken;
        public string GetAppleId()            => _appleId;
        public string GetAppleEmail()         => _appleEmail;
        public string GetAppleFullName()      => _appleFullName;

        public FusionTutorialMainState FusionTutorialMainState
        {
            get => AppConfig.SkipTutorial ? FusionTutorialMainState.Done : _fusionTutorialMainState;
            set
            {
                _fusionTutorialMainState = value;
                var d = SaveManager.Get<TutorialSaveData>();
                d.fusionMainState = value;
                SaveManager.Save(d);
                SaveManager.Flush();
                PushTutorialToServer();
            }
        }

        /// <summary>
        /// Item count of a single type (fish tanks / fish / landscapes) at which the fusion tutorial
        /// becomes relevant — a crowded collection is the cue to teach fusing.
        /// </summary>
        public const int FusionTutorialItemThreshold = 16;

        /// <summary>
        /// Flip the fusion tutorial to <see cref="FusionTutorialMainState.ReadyToShow"/> once a single
        /// item type reaches <see cref="FusionTutorialItemThreshold"/>. Called by the item managers
        /// (FishTankManager / FishManager / LandscapeManager) after creating new items. The fusion
        /// tutorial is a one-time thing, so once it's already ReadyToShow (or Done) this is a no-op —
        /// it only ever transitions the initial NotShow state, setting (and server-pushing) at most once.
        /// </summary>
        public static void MaybeReadyFusionTutorial(int itemCountOfType)
        {
            if (Instance == null) return;
            if (Instance.FusionTutorialMainState >= FusionTutorialMainState.ReadyToShow) return;
            if (itemCountOfType < FusionTutorialItemThreshold) return;
            Instance.FusionTutorialMainState = FusionTutorialMainState.ReadyToShow;
        }

        public FusionTutorialSubState FusionTutorialSubState
        {
            get => AppConfig.SkipTutorial ? FusionTutorialSubState.Done : _fusionTutorialSubState;
            set
            {
                _fusionTutorialSubState = value;
                var d = SaveManager.Get<TutorialSaveData>();
                d.fusionSubState = value;
                SaveManager.Save(d);
                SaveManager.Flush();
            }
        }

        // Fine-grained step within the Tutorial V2 flow, mirroring TutorialSubState for the free
        // tutorial. Single source of truth for the current V2 substep — TutorialV2Popup drives it and
        // TutorialDialogue reads it to attribute premium taps. Persisted like the other sub-states.
        public TutorialV2SubState TutorialV2SubState
        {
            get => AppConfig.SkipTutorial ? TutorialV2SubState.Done : _tutorialV2SubState;
            set
            {
                _tutorialV2SubState = value;
                var d = SaveManager.Get<TutorialSaveData>();
                d.v2SubState = value;
                SaveManager.Save(d);
                SaveManager.Flush();
            }
        }

        // Fine-grained step within the ftue_v3 onboarding flow (NewTutorialManager), analogous to
        // TutorialV2SubState. Single source of truth for the current ftue_v3 substep that the
        // step-advance analytics (tutorial_legacy_step) read for step_index. Persisted locally like the other
        // sub-states (not pushed to the server).
        public FtueV3SubState FtueV3SubState
        {
            get => AppConfig.SkipTutorial ? FtueV3SubState.Done : _ftueV3SubState;
            set
            {
                _ftueV3SubState = value;
                var d = SaveManager.Get<TutorialSaveData>();
                d.v3SubState = value;
                SaveManager.Save(d);
                SaveManager.Flush();
            }
        }

        // ftue_v4 (TutorialSystem "question_flow") counterpart of FtueV3SubState: the last ftue_v4
        // step-advance logged by FtueV4StepAnalytics. Persisted locally so the terminal Done event is
        // logged once even when the flow ends on a later launch (pending ChooseLogin).
        public FtueV4SubState FtueV4SubState
        {
            get => AppConfig.SkipTutorial ? FtueV4SubState.Done : _ftueV4SubState;
            set
            {
                if (_ftueV4SubState == value) return;
                _ftueV4SubState = value;
                var d = SaveManager.Get<TutorialSaveData>();
                d.v4SubState = value;
                SaveManager.Save(d);
                SaveManager.Flush();
            }
        }

        public TutorialMainState TutorialMainState
        {
            get => AppConfig.SkipTutorial ? TutorialMainState.Done : _tutorialMainState;
            set
            {
                // Onboarding drop-off: tutorial_step fires per tap but never reports the terminal
                // state, so completion rate had to be inferred. Fire once, on the real transition —
                // this setter also runs on re-saves, and ApplyServerTutorialData bypasses it
                // entirely by writing the backing field.
                // bool justCompleted = value == TutorialMainState.Done && _tutorialMainState != TutorialMainState.Done;
                _tutorialMainState = value;
                var d = SaveManager.Get<TutorialSaveData>();
                d.mainState = value;
                SaveManager.Save(d);
                SaveManager.Flush();
                PushTutorialToServer();
                // Onboarding gates the banner ad — reveal it as soon as the main tutorial completes
                // (covers every completion path: normal flow, skip, and cheat). Exception: ftue_v3
                // users. Their main tutorial (the inventory TutorialPopup) finishes here, but the
                // ftue_v3 flow continues (notification → login steps) — the banner must stay hidden
                // until the flow's real end at step_index 30 Done, where NewTutorialManager
                // .MarkFlowCompleted reveals it instead.
                if (value == TutorialMainState.Done && !NewTutorialManager.IsFlowActive())
                {
                    AdsManager.Instance?.SetReadyToShowBanner(true);
                    // if (justCompleted)
                    // {
                    //     AnalyticsManager.Instance?.LogEvent(AnalyticEvent.TutorialComplete,
                    //         new Dictionary<string, object>
                    //         {
                    //             { "last_step_index", (int)_tutorialSubState },
                    //             { "last_step_name", _tutorialSubState.ToString() },
                    //             // A Done main-state reached from a sub-state other than Done means the user
                    //             // was fast-forwarded (dev skip / cheat / old-account force-login) rather
                    //             // than tapping through onboarding.
                    //             { "completed", _tutorialSubState == TutorialSubState.Done },
                    //         });
                    // }
                }
            }
        }

        public TutorialSubState TutorialSubState
        {
            get => AppConfig.SkipTutorial ? TutorialSubState.Done : _tutorialSubState;
            set
            {
                _tutorialSubState = value;
                if (_tutorialSubState == TutorialSubState.ToHome)
                {
                    TutorialMainState = TutorialMainState.Tutorial2;
                }
                else if (_tutorialSubState == TutorialSubState.Done)
                {
                    TutorialMainState = TutorialMainState.Done;
                    FunnelTrackingService.Instance.SetFeatureName("");
                }
                EventManager.Instance.Emit(EventKey.TutorialTrigger, _tutorialSubState);
                var d = SaveManager.Get<TutorialSaveData>();
                d.subState = value;
                SaveManager.Save(d);
                SaveManager.Flush();
            }
        }

        public WalkingTutorialState WalkingTutorialState
        {
            get => _walkingTutorialState;
            set
            {
                _walkingTutorialState = value;
                var d = SaveManager.Get<TutorialSaveData>();
                d.walkingState = value;
                SaveManager.Save(d);
                SaveManager.Flush();
                PushTutorialToServer();
            }
        }

        public StarCoreTutorialState StarCoreTutorialState
        {
            get => _starCoreTutorialState;
            set
            {
                _starCoreTutorialState = value;
                var d = SaveManager.Get<TutorialSaveData>();
                d.starCoreState = value;
                SaveManager.Save(d);
                SaveManager.Flush();
                PushTutorialToServer();
            }
        }

        public KcalTutorialState KcalTutorialState
        {
            get => _kcalTutorialState;
            set
            {
                _kcalTutorialState = value;
                var d = SaveManager.Get<TutorialSaveData>();
                d.kcalState = value;
                SaveManager.Save(d);
                SaveManager.Flush();
                PushTutorialToServer();
            }
        }

        /// <summary>Apply tutorial states pulled from the server after Google login.</summary>
        public void ApplyServerTutorialData(int tutorialMainState, int fusionTutorialMainState, int walkingTutorialState = 0, int starCoreTutorialState = 0, int kcalTutorialState = 0)
        {
            _tutorialMainState       = (TutorialMainState)tutorialMainState;
            _fusionTutorialMainState = (FusionTutorialMainState)fusionTutorialMainState;
            _walkingTutorialState    = (WalkingTutorialState)walkingTutorialState;
            _starCoreTutorialState   = (StarCoreTutorialState)starCoreTutorialState;
            _kcalTutorialState       = (KcalTutorialState)kcalTutorialState;

            var tutorialData = SaveManager.Get<TutorialSaveData>();
            tutorialData.mainState       = _tutorialMainState;
            tutorialData.fusionMainState = _fusionTutorialMainState;
            tutorialData.walkingState    = _walkingTutorialState;
            tutorialData.starCoreState   = _starCoreTutorialState;
            tutorialData.kcalState       = _kcalTutorialState;
            SaveManager.Save(tutorialData);
            // Came *from* the server, so nothing is owed to it — drop any pending retry inherited
            // from the previous account.
            SetPendingPush(false);

            // Fusion Tutorial
            if (_fusionTutorialMainState == FusionTutorialMainState.ReadyToShow)
            {
                // Reset
                _fusionTutorialSubState = FusionTutorialSubState.ReadyToShowHome;
            }
            else if (_fusionTutorialMainState == FusionTutorialMainState.Done)
            {
                _fusionTutorialSubState = FusionTutorialSubState.Done;
            }

            // Tutorial
            if (_tutorialMainState == TutorialMainState.Tutorial1)
            {
                // Reset
                _tutorialSubState = TutorialSubState.HomePanel1;
                PendingInventoryReset = true;
            }
            else if (_tutorialMainState == TutorialMainState.Tutorial2)
            {
                _tutorialSubState = TutorialSubState.HomePanel2;
            }
            else if (_tutorialMainState == TutorialMainState.Done)
            {
                _tutorialSubState = TutorialSubState.Done;
            }

            SaveManager.Flush();
            LogManager.Log($"[UserService] Applied server tutorial data – tutorialMainState={_tutorialMainState} fusionTutorialMainState={_fusionTutorialMainState}");
        }

#if UNITY_EDITOR
        /// <summary>Editor-only: marks every tutorial flow (home/inventory + fusion) as completed.</summary>
        public void SkipAllTutorials()
        {
            FusionTutorialMainState = FusionTutorialMainState.Done;
            FusionTutorialSubState  = FusionTutorialSubState.Done;
            TutorialSubState        = TutorialSubState.Done;
        }
#endif

        /// <summary>
        /// Update server-derived premium status and persist it.
        /// Only touches KEY_USER_IS_PREMIUM — does not affect KEY_HAS_ACTIVE_SUBS.
        /// Applies FishTank benefits when IsSubscribed() is true after the update.
        /// </summary>
        public void SetIsPremium(bool isPremium)
        {
            _isPremium = isPremium;
            var d = SaveManager.Get<SubscriptionSaveData>();
            d.isPremium = isPremium;
            SaveManager.Save(d);
            if (IsSubscribed()) ApplyPremiumBenefits();
            SaveManager.Flush();
            LogManager.Log($"[UserService] isPremium updated: {isPremium}");
        }

        /// <summary>
        /// Update local IAP subscription status and persist it.
        /// Only touches KEY_HAS_ACTIVE_SUBS — does not affect KEY_USER_IS_PREMIUM.
        /// Applies FishTank benefits when IsSubscribed() is true after the update.
        /// </summary>
        public void SetHasActiveSubs(bool hasActiveSubs)
        {
            _hasActiveSubs = hasActiveSubs;
            var d = SaveManager.Get<SubscriptionSaveData>();
            d.hasActiveSubs = hasActiveSubs;
            SaveManager.Save(d);
            if (IsSubscribed()) ApplyPremiumBenefits();
            SaveManager.Flush();
            LogManager.Log($"[UserService] hasActiveSubs updated: {hasActiveSubs}");
        }

        private void ApplyPremiumBenefits()
        {
            Inventory.FishTankManager.Instance?.SetStarCoreMultiplier(Shop.SubscriptionBenefitConfig.StarCoreRewardMultiplier);
            Inventory.FishTankManager.Instance?.SetCooldownMultiplier(Shop.SubscriptionBenefitConfig.CooldownMultiplier);
        }
        

        /// <summary>Wipe all stored credentials (memory + PlayerPrefs).</summary>
        public void ClearUserData()
        {
            _guestName     = null;
            _clientSecret  = null;
            _userName      = null;
            _googleJwt     = null;
            _googleId      = null;
            _googleEmail   = null;
            _appleIdentityToken = null;
            _appleId            = null;
            _appleEmail         = null;
            _appleFullName      = null;
            _isPremium     = false;
            _hasActiveSubs = false;

            var credentials = SaveManager.Get<UserCredentialsSaveData>();
            credentials.guestName          = null;
            credentials.clientSecret       = null;
            credentials.userName           = null;
            credentials.googleLinked       = false;
            credentials.googleJwt          = null;
            credentials.googleId           = null;
            credentials.googleEmail        = null;
            credentials.appleLinked        = false;
            credentials.appleIdentityToken = null;
            credentials.appleId            = null;
            credentials.appleEmail         = null;
            credentials.appleFullName      = null;
            SaveManager.Save(credentials);

            var subscription = SaveManager.Get<SubscriptionSaveData>();
            subscription.isPremium     = false;
            subscription.hasActiveSubs = false;
            SaveManager.Save(subscription);

            SaveManager.Flush();
        }
        
        public void ResetTutorialState()
        {
            Instance.TutorialMainState = TutorialMainState.Tutorial1;
            Instance.TutorialSubState = TutorialSubState.HomePanel1;
            Instance.FusionTutorialMainState = FusionTutorialMainState.NotShow;
            Instance.FusionTutorialSubState = FusionTutorialSubState.ReadyToShowHome;
            Instance.TutorialV2SubState = TutorialV2SubState.Introduce;
            Instance.FtueV3SubState = FtueV3SubState.Introduce;
            Instance.FtueV4SubState = FtueV4SubState.Welcome;

            var d = SaveManager.Get<TutorialSaveData>();
            d.mainState       = TutorialMainState.Tutorial1;
            d.subState        = TutorialSubState.HomePanel1;
            d.fusionMainState = FusionTutorialMainState.NotShow;
            d.fusionSubState  = FusionTutorialSubState.ReadyToShowHome;
            d.v2SubState      = TutorialV2SubState.Introduce;
            d.v3SubState      = FtueV3SubState.Introduce;
            d.v4SubState      = FtueV4SubState.Welcome;
            SaveManager.Save(d);
            SaveManager.Flush();

            UnityEngine.PlayerPrefs.DeleteKey("NewTutorial_CurrentModule");
            UnityEngine.PlayerPrefs.DeleteKey("TutorialV2_Completed");
            UnityEngine.PlayerPrefs.DeleteKey("NewTutorial_TankIndex");
            UnityEngine.PlayerPrefs.DeleteKey("NewTutorial_OfferShown");
            UnityEngine.PlayerPrefs.DeleteKey("NewTutorial_BoughtPremiumInOffer");
            UnityEngine.PlayerPrefs.Save();
        }

        /// <summary>
        /// Re-write the current in-memory credentials back to SaveManager.
        /// Called by <see cref="ServerBackup"/> immediately after
        /// <c>SaveManager.DeleteAll()</c> wipes all keys, so subsequent API calls
        /// can still sign requests with the correct credentials.
        /// </summary>
        public void PersistCredentials()
        {
            if (string.IsNullOrEmpty(_guestName)) return;

            var d = SaveManager.Get<UserCredentialsSaveData>();
            d.guestName    = _guestName;
            d.clientSecret = _clientSecret ?? "";
            d.userName     = _userName    ?? _guestName;
            d.googleLinked = !string.IsNullOrEmpty(_googleId);
            d.appleLinked  = !string.IsNullOrEmpty(_appleId);
            if (!string.IsNullOrEmpty(_googleJwt))          d.googleJwt          = _googleJwt;
            if (!string.IsNullOrEmpty(_googleId))           d.googleId           = _googleId;
            if (!string.IsNullOrEmpty(_googleEmail))        d.googleEmail        = _googleEmail;
            if (!string.IsNullOrEmpty(_appleIdentityToken)) d.appleIdentityToken = _appleIdentityToken;
            if (!string.IsNullOrEmpty(_appleId))            d.appleId            = _appleId;
            if (!string.IsNullOrEmpty(_appleEmail))         d.appleEmail         = _appleEmail;
            if (!string.IsNullOrEmpty(_appleFullName))      d.appleFullName      = _appleFullName;
            SaveManager.Save(d);
            SaveManager.Flush();
            LogManager.Log("[UserService] PersistCredentials – credentials re-saved after DeleteAll.");
        }

        /// <summary>
        /// Async-wait until a user name is available (polls every 500 ms).
        /// Mirrors: userService.waitForUserName()
        /// </summary>
        public async Task<string> WaitForUserNameAsync()
        {
            while (string.IsNullOrEmpty(_userName))
                await Task.Delay(500);
            return _userName;
        }
    }
}

