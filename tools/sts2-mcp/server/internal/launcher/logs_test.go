package launcher_test

import (
	"os"
	"path/filepath"
	"testing"

	"github.com/vmservice/sts2-mcp/internal/launcher"
)

func TestLogReaderTailCursorFilterAndTruncation(t *testing.T) {
	dir := t.TempDir()
	logPath := filepath.Join(dir, "godot.log")
	reader := launcher.NewLogReader(logPath)

	// Missing file returns exists=false cleanly.
	missing, err := reader.Read(launcher.LogQuery{})
	if err != nil {
		t.Fatalf("missing file read: %v", err)
	}
	if missing.Exists || len(missing.Lines) != 0 {
		t.Fatalf("unexpected missing result: %+v", missing)
	}

	initial := "[INFO] Booting STS2\n[WARN] Mod XYZ missing min_game_version\n[ERROR] Failed to load sample\n"
	if err := os.WriteFile(logPath, []byte(initial), 0o644); err != nil {
		t.Fatalf("write log: %v", err)
	}

	// Filter by ERROR + regex.
	errRes, err := reader.Read(launcher.LogQuery{LevelFilter: "ERROR", Regex: "sample"})
	if err != nil {
		t.Fatalf("read filtered: %v", err)
	}
	if !errRes.Exists || len(errRes.Lines) != 1 || errRes.Lines[0] != "[ERROR] Failed to load sample" {
		t.Fatalf("unexpected error filter result: %+v", errRes)
	}

	// Incremental read with partial trailing line should not advance past incomplete line.
	if err := os.WriteFile(logPath, []byte(initial+"[INFO] PartialLineWithoutNewline"), 0o644); err != nil {
		t.Fatalf("append partial: %v", err)
	}
	inc1, err := reader.Read(launcher.LogQuery{SinceCursor: errRes.NextCursor})
	if err != nil {
		t.Fatalf("incremental partial read: %v", err)
	}
	if len(inc1.Lines) != 0 || inc1.NextCursor != errRes.NextCursor {
		t.Fatalf("expected partial line not to advance cursor: %+v", inc1)
	}

	// Complete the line and verify cursor advances.
	if err := os.WriteFile(logPath, []byte(initial+"[INFO] PartialLineWithoutNewline\n"), 0o644); err != nil {
		t.Fatalf("complete line: %v", err)
	}
	inc2, err := reader.Read(launcher.LogQuery{SinceCursor: inc1.NextCursor})
	if err != nil {
		t.Fatalf("incremental complete read: %v", err)
	}
	if len(inc2.Lines) != 1 || inc2.Lines[0] != "[INFO] PartialLineWithoutNewline" {
		t.Fatalf("unexpected completed incremental read: %+v", inc2)
	}

	// Truncation/log rotation resets cursor and marks truncated=true.
	if err := os.WriteFile(logPath, []byte("[INFO] New session\n"), 0o644); err != nil {
		t.Fatalf("truncate log: %v", err)
	}
	rot, err := reader.Read(launcher.LogQuery{SinceCursor: inc2.NextCursor})
	if err != nil {
		t.Fatalf("rotated read: %v", err)
	}
	if !rot.Truncated || len(rot.Lines) != 1 || rot.Lines[0] != "[INFO] New session" {
		t.Fatalf("unexpected rotation result: %+v", rot)
	}
}
