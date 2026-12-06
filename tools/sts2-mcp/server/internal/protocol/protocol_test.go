package protocol_test

import (
	"encoding/json"
	"os"
	"path/filepath"
	"testing"

	"github.com/vmservice/sts2-mcp/internal/protocol"
)

func protocolDir(t *testing.T) string {
	t.Helper()
	dir := filepath.Clean(filepath.Join("..", "..", "..", "protocol"))
	if _, err := os.Stat(filepath.Join(dir, "protocol.json")); err != nil {
		t.Fatalf("failed to locate protocol directory %s: %v", dir, err)
	}
	return dir
}

func TestProtocolSpecMatchesGoConstants(t *testing.T) {
	raw, err := os.ReadFile(filepath.Join(protocolDir(t), "protocol.json"))
	if err != nil {
		t.Fatalf("read protocol.json: %v", err)
	}

	var spec struct {
		ProtocolVersion string   `json:"protocol_version"`
		Framing         string   `json:"framing"`
		DefaultMode     string   `json:"default_mode"`
		VerifyProfileID int      `json:"verify_profile_id"`
		Ports           struct {
			TCPDefault  int   `json:"tcp_default"`
			HTTPDefault int   `json:"http_default"`
			Avoid       []int `json:"avoid"`
		} `json:"ports"`
		ErrorCodes map[string]int `json:"error_codes"`
	}
	if err := json.Unmarshal(raw, &spec); err != nil {
		t.Fatalf("unmarshal protocol.json: %v", err)
	}

	if spec.ProtocolVersion != protocol.ProtocolVersion {
		t.Fatalf("protocol_version=%q, want %q", spec.ProtocolVersion, protocol.ProtocolVersion)
	}
	if spec.Framing != "ndjson" || spec.DefaultMode != "play" {
		t.Fatalf("unexpected framing/default_mode: %+v", spec)
	}
	if spec.VerifyProfileID != protocol.VerifyProfileID {
		t.Fatalf("verify_profile_id=%d, want %d", spec.VerifyProfileID, protocol.VerifyProfileID)
	}
	if spec.Ports.TCPDefault != protocol.DefaultTCPPort {
		t.Fatalf("tcp_default=%d, want %d", spec.Ports.TCPDefault, protocol.DefaultTCPPort)
	}
	for _, port := range spec.Ports.Avoid {
		if err := protocol.ValidateTCPPort(port); err == nil {
			t.Fatalf("expected avoided port %d to fail validation", port)
		}
	}

	wantCodes := map[string]int{
		"PARSE_ERROR":        protocol.CodeParseError,
		"INVALID_REQUEST":    protocol.CodeInvalidRequest,
		"METHOD_NOT_FOUND":   protocol.CodeMethodNotFound,
		"INVALID_PARAMS":     protocol.CodeInvalidParams,
		"INTERNAL_ERROR":     protocol.CodeInternalError,
		"ERR_UNAUTHORIZED":   protocol.CodeUnauthorized,
		"ERR_MODE_FORBIDDEN": protocol.CodeModeForbidden,
		"ERR_WRONG_PROFILE":  protocol.CodeWrongProfile,
		"ERR_NOT_READY":      protocol.CodeNotReady,
		"ERR_TIMEOUT":        protocol.CodeTimeout,
		"ERR_SHUTDOWN":       protocol.CodeShutdown,
	}
	for name, want := range wantCodes {
		if got := spec.ErrorCodes[name]; got != want {
			t.Fatalf("error_codes[%s]=%d, want %d", name, got, want)
		}
	}
}

func TestGoldenFixturesParity(t *testing.T) {
	fixturesDir := filepath.Join(protocolDir(t), "fixtures")

	readFixture := func(name string) []byte {
		data, err := os.ReadFile(filepath.Join(fixturesDir, name))
		if err != nil {
			t.Fatalf("read fixture %s: %v", name, err)
		}
		return data
	}

	var authReq protocol.Request
	if err := json.Unmarshal(readFixture("auth_request.json"), &authReq); err != nil {
		t.Fatalf("unmarshal auth_request: %v", err)
	}
	if authReq.Method != "system/auth" {
		t.Fatalf("auth_request method=%q", authReq.Method)
	}

	var authResp protocol.Response
	if err := json.Unmarshal(readFixture("auth_response.json"), &authResp); err != nil {
		t.Fatalf("unmarshal auth_response: %v", err)
	}
	var authRes protocol.AuthResult
	if err := json.Unmarshal(authResp.Result, &authRes); err != nil {
		t.Fatalf("unmarshal auth_response result: %v", err)
	}
	if !authRes.Authenticated || authRes.Mode != "verify" || authRes.Pid != 4242 {
		t.Fatalf("unexpected auth result: %+v", authRes)
	}

	var statusResp protocol.Response
	if err := json.Unmarshal(readFixture("status_response.json"), &statusResp); err != nil {
		t.Fatalf("unmarshal status_response: %v", err)
	}
	var status protocol.StatusResult
	if err := json.Unmarshal(statusResp.Result, &status); err != nil {
		t.Fatalf("unmarshal status result: %v", err)
	}
	if !status.Connected || !status.MainMenuReady || !status.DeferredStartupComplete || status.ProfileID == nil || *status.ProfileID != 3 {
		t.Fatalf("unexpected status fixture: %+v", status)
	}
	if len(status.Mods) != 1 || status.Mods[0].ID != "Sts2McpBridge" || status.Mods[0].AffectsGameplay {
		t.Fatalf("unexpected status mods: %+v", status.Mods)
	}

	var sdResp protocol.Response
	if err := json.Unmarshal(readFixture("verify_shutdown_response.json"), &sdResp); err != nil {
		t.Fatalf("unmarshal verify_shutdown_response: %v", err)
	}
	var sd protocol.VerifyShutdownResult
	if err := json.Unmarshal(sdResp.Result, &sd); err != nil {
		t.Fatalf("unmarshal verify_shutdown result: %v", err)
	}
	if !sd.Ok || !sd.Quitting || sd.ProfileID != 3 || !sd.SaveBeforeQuit {
		t.Fatalf("unexpected verify_shutdown result: %+v", sd)
	}

	errFixtures := map[string]int{
		"auth_unauthorized_error.json": protocol.CodeUnauthorized,
		"mode_forbidden_error.json":    protocol.CodeModeForbidden,
		"wrong_profile_error.json":     protocol.CodeWrongProfile,
		"method_not_found_error.json":  protocol.CodeMethodNotFound,
	}
	for file, wantCode := range errFixtures {
		var resp protocol.Response
		if err := json.Unmarshal(readFixture(file), &resp); err != nil {
			t.Fatalf("unmarshal %s: %v", file, err)
		}
		if resp.Error == nil || resp.Error.Code != wantCode {
			t.Fatalf("%s error=%+v, want code %d", file, resp.Error, wantCode)
		}
	}
}
