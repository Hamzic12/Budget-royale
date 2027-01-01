using ClashRoyale.Multiplayer;
using ClashRoyale.Multiplayer.Transport;
using UnityEngine;
using UnityEngine.UI;

namespace ClashRoyale.UI
{
    /// <summary>
    /// Multiplayer lobby overlay (opened from the main menu MULTIPLAYER button).
    /// Entry view: transport pills (Relay / Steam), HOST GAME, join code input + JOIN.
    /// Lobby view: host card, second-player card (empty slot -> Steam invite overlay),
    /// join code + COPY + INVITE, START GAME (host only, needs a connected second player), BACK/LEAVE.
    /// Polls NetworkSessionManager state every frame while open; listens for Steam invites while closed.
    /// </summary>
    public class LobbyUIController : MonoBehaviour
    {
        [Header("Root")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private GameObject entryGroup;
        [SerializeField] private GameObject lobbyGroup;

        [Header("Transport Pills")]
        [SerializeField] private Button relayButton;
        [SerializeField] private Button steamButton;
        [SerializeField] private Text relayLabel;
        [SerializeField] private Text steamLabel;

        [Header("Entry View")]
        [SerializeField] private Button hostButton;
        [SerializeField] private InputField joinCodeInput;
        [SerializeField] private Button joinButton;
        [SerializeField] private Text localPlayerText;
        [SerializeField] private Text deckInfoText;

        [Header("Lobby View")]
        [SerializeField] private Text hostNameText;
        [SerializeField] private Text hostRoleText;
        [SerializeField] private Button guestCardButton;
        [SerializeField] private Image guestIconImage;
        [SerializeField] private Text guestNameText;
        [SerializeField] private Text guestStatusText;
        [SerializeField] private Text joinCodeCaptionText;
        [SerializeField] private Text joinCodeText;
        [SerializeField] private Button copyCodeButton;
        [SerializeField] private Button inviteButton;
        [SerializeField] private Button startButton;
        [SerializeField] private Text startButtonLabel;
        [SerializeField] private Button backButton;
        [SerializeField] private Text backButtonLabel;

        [Header("Common")]
        [SerializeField] private Text statusText;

        private static readonly Color GoldColor = new Color(1f, 0.84f, 0.22f, 1f);
        private static readonly Color WarmWhite = new Color(1f, 0.98f, 0.941f, 1f);
        private static readonly Color HintColor = new Color(0.64f, 0.72f, 0.86f, 1f);
        private static readonly Color StatusColor = new Color(0.84f, 0.9f, 1f, 1f);
        private static readonly Color ReadyColor = new Color(0.48f, 0.95f, 0.56f, 1f);
        private static readonly Color ErrorColor = new Color(1f, 0.45f, 0.42f, 1f);
        private static readonly Color ToastColor = new Color(1f, 0.86f, 0.45f, 1f);
        private static readonly Color PillActiveLabel = new Color(1f, 0.92f, 0.5f, 1f);
        private static readonly Color PillInactiveLabel = new Color(0.84f, 0.88f, 0.96f, 1f);

        private NetworkSessionManager _session;
        private bool _initialized;
        private bool _subscribed;

        private Sprite _pillSprite;
        private Sprite _pillActiveSprite;
        private Sprite _slotSprite;
        private Sprite _playerIconSprite;

        private string _toastMessage;
        private float _toastUntil;
        private float _nextDeckInfoRefresh;
        private string _previewLocalName;
        private MultiplayerTransportKind _previewTransport;
        private bool _hasPreviewName;

        public bool IsOpen => panelRoot != null && panelRoot.activeSelf;

        private void Awake()
        {
            EnsureInitialized();
        }

        private void Start()
        {
            EnsureInitialized();
        }

        private void OnDestroy()
        {
            if (_session != null && _subscribed)
            {
                _session.InviteReceived -= HandleInviteReceived;
                _subscribed = false;
            }
        }

        private void EnsureInitialized()
        {
            if (_initialized) return;
            _initialized = true;

            _pillSprite = Resources.Load<Sprite>("UI/UI_Filter_Pill");
            _pillActiveSprite = Resources.Load<Sprite>("UI/UI_Filter_Pill_Active");
            _slotSprite = Resources.Load<Sprite>("UI/UI_CardSlot_Empty");
            _playerIconSprite = Resources.Load<Sprite>("UI/UI_Icon_DeckCards");

            if (relayButton != null) relayButton.onClick.AddListener(() => SetTransport(MultiplayerTransportKind.Relay));
            if (steamButton != null) steamButton.onClick.AddListener(() => SetTransport(MultiplayerTransportKind.Steam));
            if (hostButton != null) hostButton.onClick.AddListener(OnHostClicked);
            if (joinButton != null) joinButton.onClick.AddListener(OnJoinClicked);
            if (guestCardButton != null) guestCardButton.onClick.AddListener(OnGuestCardClicked);
            if (copyCodeButton != null) copyCodeButton.onClick.AddListener(OnCopyCodeClicked);
            if (inviteButton != null) inviteButton.onClick.AddListener(OnInviteClicked);
            if (startButton != null) startButton.onClick.AddListener(OnStartClicked);
            if (backButton != null) backButton.onClick.AddListener(OnBackClicked);

            if (panelRoot != null) panelRoot.SetActive(false);
            ResolveSession();
        }

        private void ResolveSession()
        {
            if (_session == null)
            {
                _session = NetworkSessionManager.Instance;
            }

            if (_session == null)
            {
                _session = FindAnyObjectByType<NetworkSessionManager>();
            }

            if (_session != null && !_subscribed)
            {
                _session.InviteReceived += HandleInviteReceived;
                _subscribed = true;
            }
        }

        public void Open()
        {
            EnsureInitialized();
            ResolveSession();

            if (panelRoot != null) panelRoot.SetActive(true);
            _nextDeckInfoRefresh = 0f;
            Refresh();
        }

        public void Close()
        {
            if (panelRoot != null && panelRoot.activeSelf)
            {
                panelRoot.SetActive(false);
            }
        }

        private void Update()
        {
            if (panelRoot == null || !panelRoot.activeSelf) return;
            ResolveSession();
            Refresh();
        }

        private void Refresh()
        {
            if (_session == null)
            {
                SetStatus("MULTIPLAYER IS NOT READY.", ErrorColor);
                return;
            }

            SessionState state = _session.State;
            bool inLobby = state == SessionState.InLobby || state == SessionState.InMatch;

            if (entryGroup != null) entryGroup.SetActive(!inLobby);
            if (lobbyGroup != null) lobbyGroup.SetActive(inLobby);

            RefreshTransportPills();
            RefreshStatus(state);

            if (inLobby)
            {
                RefreshLobbyView(state);
            }
            else
            {
                RefreshEntryView(state);
            }
        }

        private void RefreshTransportPills()
        {
            bool canSwitch = _session != null && _session.State == SessionState.Offline;
            bool relaySelected = _session != null && _session.SelectedTransport == MultiplayerTransportKind.Relay;

            if (relayButton != null)
            {
                relayButton.interactable = canSwitch;
                Image img = relayButton.GetComponent<Image>();
                if (img != null && _pillSprite != null)
                {
                    img.sprite = relaySelected ? (_pillActiveSprite ?? _pillSprite) : _pillSprite;
                    img.type = Image.Type.Sliced;
                }
            }

            if (steamButton != null)
            {
                steamButton.interactable = canSwitch;
                Image img = steamButton.GetComponent<Image>();
                if (img != null && _pillSprite != null)
                {
                    img.sprite = !relaySelected ? (_pillActiveSprite ?? _pillSprite) : _pillSprite;
                    img.type = Image.Type.Sliced;
                }
            }

            if (relayLabel != null) relayLabel.color = relaySelected ? PillActiveLabel : PillInactiveLabel;
            if (steamLabel != null) steamLabel.color = !relaySelected ? PillActiveLabel : PillInactiveLabel;
        }

        private void RefreshStatus(SessionState state)
        {
            if (statusText == null || _session == null) return;

            if (Time.unscaledTime < _toastUntil && !string.IsNullOrEmpty(_toastMessage))
            {
                SetStatus(_toastMessage, ToastColor);
                return;
            }

            if (!string.IsNullOrEmpty(_session.LastError))
            {
                SetStatus(_session.LastError, ErrorColor);
                return;
            }

            if (!string.IsNullOrEmpty(_session.StatusMessage))
            {
                SetStatus(_session.StatusMessage, state == SessionState.InMatch ? ToastColor : StatusColor);
                return;
            }

            SetStatus("HOST OR JOIN A ROOM TO PLAY 1V1.", HintColor);
        }

        private void RefreshEntryView(SessionState state)
        {
            bool offline = state == SessionState.Offline;

            if (hostButton != null) hostButton.interactable = offline;
            if (joinButton != null) joinButton.interactable = offline;
            if (joinCodeInput != null) joinCodeInput.interactable = offline;

            if (localPlayerText != null && _session != null)
            {
                string name = !string.IsNullOrEmpty(_session.LocalPlayerName)
                    ? _session.LocalPlayerName
                    : GetPreviewLocalName();
                localPlayerText.text = "YOU: " + name;
            }

            if (deckInfoText != null && _session != null && Time.unscaledTime >= _nextDeckInfoRefresh)
            {
                _nextDeckInfoRefresh = Time.unscaledTime + 0.5f;
                if (_session.TryResolveLocalDeck(out _, out string deckError))
                {
                    deckInfoText.text = "DECK: 8/8 READY";
                    deckInfoText.color = ReadyColor;
                }
                else
                {
                    deckInfoText.text = "DECK: " + deckError;
                    deckInfoText.color = ErrorColor;
                }
            }

            RefreshBackButton(state);
        }

        private void RefreshLobbyView(SessionState state)
        {
            bool host = _session.IsHost;
            bool steam = _session.SelectedTransport == MultiplayerTransportKind.Steam;
            bool guestReady = !host || _session.GuestConnected;
            bool inMatch = state == SessionState.InMatch;

            if (hostNameText != null)
            {
                string hostName = host
                    ? (!string.IsNullOrEmpty(_session.LocalPlayerName) ? _session.LocalPlayerName : (_session.HostName ?? NetworkDeckValidator.FallbackHostName))
                    : (_session.HostName ?? NetworkDeckValidator.FallbackHostName);
                hostNameText.text = hostName;
                hostNameText.color = WarmWhite;
            }
            if (hostRoleText != null)
            {
                hostRoleText.text = "HOST";
                hostRoleText.color = GoldColor;
            }

            if (guestNameText != null && guestStatusText != null && guestIconImage != null)
            {
                if (guestReady)
                {
                    if (_playerIconSprite != null)
                    {
                        guestIconImage.sprite = _playerIconSprite;
                        guestIconImage.color = Color.white;
                    }
                    guestNameText.text = host
                        ? (_session.GuestName ?? NetworkDeckValidator.FallbackGuestName)
                        : (!string.IsNullOrEmpty(_session.LocalPlayerName) ? _session.LocalPlayerName : NetworkDeckValidator.FallbackGuestName);
                    guestNameText.color = WarmWhite;
                    guestStatusText.text = "READY";
                    guestStatusText.color = ReadyColor;
                }
                else
                {
                    if (_slotSprite != null)
                    {
                        guestIconImage.sprite = _slotSprite;
                        guestIconImage.color = new Color(0.78f, 0.83f, 0.94f, 1f);
                    }
                    guestNameText.text = steam ? "ADD PLAYER" : "WAITING...";
                    guestNameText.color = steam ? GoldColor : HintColor;
                    guestStatusText.text = steam ? "CLICK TO INVITE A FRIEND" : "WAITING FOR PLAYER";
                    guestStatusText.color = HintColor;
                }
            }

            if (guestCardButton != null)
            {
                guestCardButton.interactable = host && !guestReady && !inMatch;
            }

            string code = _session.JoinCode ?? string.Empty;
            if (joinCodeText != null)
            {
                joinCodeText.text = string.IsNullOrEmpty(code) ? "-----" : code;
                joinCodeText.fontSize = code.Length > 10 ? 16 : 26;
            }
            if (joinCodeCaptionText != null)
            {
                joinCodeCaptionText.text = steam ? "STEAM LOBBY ID" : "JOIN CODE";
            }
            if (copyCodeButton != null)
            {
                copyCodeButton.interactable = !string.IsNullOrEmpty(code);
            }
            if (inviteButton != null)
            {
                inviteButton.gameObject.SetActive(host && steam && !inMatch);
            }

            if (startButton != null)
            {
                startButton.gameObject.SetActive(host);
                startButton.interactable = host && _session.GuestConnected && state == SessionState.InLobby;
            }
            if (startButtonLabel != null)
            {
                startButtonLabel.text = inMatch ? "STARTING..." : "START GAME";
            }

            RefreshBackButton(state);
        }

        private void RefreshBackButton(SessionState state)
        {
            if (backButtonLabel != null)
            {
                switch (state)
                {
                    case SessionState.StartingHost:
                    case SessionState.StartingClient:
                        backButtonLabel.text = "CANCEL";
                        break;
                    case SessionState.InLobby:
                    case SessionState.InMatch:
                        backButtonLabel.text = "LEAVE";
                        break;
                    default:
                        backButtonLabel.text = "BACK";
                        break;
                }
            }
        }

        private string GetPreviewLocalName()
        {
            if (!_hasPreviewName || _previewTransport != _session.SelectedTransport)
            {
                _previewTransport = _session.SelectedTransport;
                _previewLocalName = PlayerProfile.GetLocalName(_previewTransport == MultiplayerTransportKind.Steam);
                _hasPreviewName = true;
            }
            return _previewLocalName;
        }

        private void SetStatus(string message, Color color)
        {
            if (statusText == null) return;
            statusText.text = message ?? string.Empty;
            statusText.color = color;
        }

        private void ShowToast(string message)
        {
            _toastMessage = message;
            _toastUntil = Time.unscaledTime + 2.5f;
        }

        private void SetTransport(MultiplayerTransportKind kind)
        {
            if (_session == null) return;
            _hasPreviewName = false;
            _nextDeckInfoRefresh = 0f;
            _session.SetSelectedTransport(kind);
            Refresh();
        }

        private async void OnHostClicked()
        {
            if (_session == null) return;
            try
            {
                await _session.HostAsync();
            }
            catch (System.Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        private async void OnJoinClicked()
        {
            if (_session == null) return;
            string code = joinCodeInput != null ? joinCodeInput.text : string.Empty;
            try
            {
                await _session.JoinAsync(code);
            }
            catch (System.Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        private void OnGuestCardClicked()
        {
            if (_session == null) return;

            bool host = _session.IsHost;
            if (!host || _session.GuestConnected || _session.State != SessionState.InLobby) return;

            if (_session.SelectedTransport == MultiplayerTransportKind.Steam)
            {
                OpenSteamInvite();
            }
            else
            {
                CopyJoinCode();
            }
        }

        private void OnCopyCodeClicked()
        {
            CopyJoinCode();
        }

        private bool CopyJoinCodeSilent()
        {
            if (_session == null || string.IsNullOrEmpty(_session.JoinCode)) return false;
            GUIUtility.systemCopyBuffer = _session.JoinCode;
            return true;
        }

        private void CopyJoinCode()
        {
            if (!CopyJoinCodeSilent()) return;
            ShowToast("CODE COPIED");
            Refresh();
        }

        private void OnInviteClicked()
        {
            if (_session == null) return;
            OpenSteamInvite();
        }

        private void OpenSteamInvite()
        {
            if (_session == null) return;

            bool overlayOpened = _session.OpenInviteUI(out string error);
            // Always copy the lobby ID too: the Steam overlay cannot open when the game was
            // not launched through Steam (e.g. Editor) or when the overlay is disabled.
            bool copied = CopyJoinCodeSilent();

            if (overlayOpened)
            {
                ShowToast(copied ? "INVITE OVERLAY OPENED - LOBBY ID COPIED" : "INVITE OVERLAY OPENED");
            }
            else if (copied)
            {
                ShowToast("STEAM OVERLAY UNAVAILABLE - LOBBY ID COPIED");
            }
            else if (!string.IsNullOrEmpty(error))
            {
                ShowToast(error);
            }
            else
            {
                ShowToast("INVITE UNAVAILABLE.");
            }

            Refresh();
        }

        private void OnStartClicked()
        {
            if (_session == null) return;
            _session.StartMatch();
        }

        private void OnBackClicked()
        {
            if (_session == null)
            {
                Close();
                return;
            }

            if (_session.State == SessionState.Offline)
            {
                Close();
                return;
            }

            _session.LeaveSession();
            _hasPreviewName = false;
            _nextDeckInfoRefresh = 0f;
        }

        private void HandleInviteReceived(string lobbyCode)
        {
            Open();

            if (_session == null || _session.State != SessionState.Offline) return;

            _session.SetSelectedTransport(MultiplayerTransportKind.Steam);
            if (joinCodeInput != null) joinCodeInput.text = lobbyCode ?? string.Empty;
            _hasPreviewName = false;
            _nextDeckInfoRefresh = 0f;
            ShowToast("STEAM INVITE ACCEPTED - JOINING...");
            JoinFromInviteAsync(lobbyCode);
        }

        private async void JoinFromInviteAsync(string lobbyCode)
        {
            try
            {
                await _session.JoinAsync(lobbyCode);
            }
            catch (System.Exception ex)
            {
                Debug.LogException(ex);
            }
        }
    }
}
