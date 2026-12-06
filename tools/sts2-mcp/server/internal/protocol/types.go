package protocol

import (
	"encoding/json"
	"fmt"
	"strings"
)

const (
	ProtocolVersion = "0.1.0"
	DefaultTCPPort  = 49100
	DefaultHTTPAddr = "127.0.0.1:49101"

	ForbiddenRelicsPort      = 49000
	ForbiddenMultiplayerPort = 33771
	VerifyProfileID          = 3
)

const (
	CodeParseError     = -32700
	CodeInvalidRequest = -32600
	CodeMethodNotFound = -32601
	CodeInvalidParams  = -32602
	CodeInternalError  = -32603

	CodeUnauthorized  = -32001
	CodeModeForbidden = -32002
	CodeWrongProfile  = -32003
	CodeNotReady      = -32004
	CodeTimeout       = -32005
	CodeShutdown      = -32006
	CodeInvalidAction = -32007
)

type Mode string

const (
	ModePlay   Mode = "play"
	ModeVerify Mode = "verify"
)

func ParseMode(raw string) (Mode, error) {
	switch strings.ToLower(strings.TrimSpace(raw)) {
	case "", string(ModePlay):
		return ModePlay, nil
	case string(ModeVerify):
		return ModeVerify, nil
	default:
		return "", fmt.Errorf("invalid mode %q: expected 'play' or 'verify'", raw)
	}
}

func ValidateTCPPort(port int) error {
	if port == 0 {
		return nil
	}
	if port < 1 || port > 65535 {
		return fmt.Errorf("invalid TCP port %d", port)
	}
	if port == ForbiddenRelicsPort || port == ForbiddenMultiplayerPort {
		return fmt.Errorf("TCP port %d is reserved (49000=SlayTheRelicsExporter, 33771=STS2 multiplayer)", port)
	}
	return nil
}

type Request struct {
	JSONRPC string `json:"jsonrpc"`
	ID      any    `json:"id"`
	Method  string `json:"method"`
	Params  any    `json:"params,omitempty"`
}

type Response struct {
	JSONRPC string          `json:"jsonrpc"`
	ID      json.RawMessage `json:"id"`
	Result  json.RawMessage `json:"result,omitempty"`
	Error   *RPCError       `json:"error,omitempty"`
}

type RPCError struct {
	Code    int             `json:"code"`
	Message string          `json:"message"`
	Data    json.RawMessage `json:"data,omitempty"`
}

func (e *RPCError) Error() string {
	return fmt.Sprintf("rpc error %d: %s", e.Code, e.Message)
}

type AuthParams struct {
	Token string `json:"token"`
}

type AuthResult struct {
	Authenticated   bool   `json:"authenticated"`
	Mode            string `json:"mode"`
	Pid             int    `json:"pid"`
	ProtocolVersion string `json:"protocol_version"`
}

type ModStatusInfo struct {
	ID              string  `json:"id"`
	Name            *string `json:"name,omitempty"`
	Version         *string `json:"version,omitempty"`
	State           string  `json:"state"`
	AffectsGameplay bool    `json:"affects_gameplay"`
	Source          string  `json:"source"`
}

type StatusResult struct {
	Connected               bool            `json:"connected"`
	ProtocolVersion         string          `json:"protocol_version"`
	BridgeVersion           string          `json:"bridge_version"`
	Mode                    string          `json:"mode"`
	Pid                     int             `json:"pid"`
	GameVersion             *string         `json:"game_version,omitempty"`
	ModManagerState         string          `json:"mod_manager_state"`
	GameReady               bool            `json:"game_ready"`
	MainMenuReady           bool            `json:"main_menu_ready"`
	DeferredStartupComplete bool            `json:"deferred_startup_complete"`
	ProfileInitialized      bool            `json:"profile_initialized"`
	ProfileID               *int            `json:"profile_id,omitempty"`
	HudBadgeAttached        bool            `json:"hud_badge_attached"`
	Mods                    []ModStatusInfo `json:"mods"`
}

type VerifyShutdownParams struct {
	SaveBeforeQuit *bool `json:"save_before_quit,omitempty"`
}

type VerifyShutdownResult struct {
	Ok             bool `json:"ok"`
	Quitting       bool `json:"quitting"`
	ProfileID      int  `json:"profile_id"`
	SaveBeforeQuit bool `json:"save_before_quit"`
}
