package launcher

import (
	"bytes"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"regexp"
	"runtime"
	"strconv"
	"strings"
)

const (
	DefaultMaxLogLines = 200
	MaxAllowedLogLines = 2000
	TailScanLimitBytes = 2 * 1024 * 1024
)

type LogQuery struct {
	SinceCursor string `json:"since_cursor,omitempty"`
	LevelFilter string `json:"level_filter,omitempty"`
	Regex       string `json:"regex,omitempty"`
	MaxLines    int    `json:"max_lines,omitempty"`
}

type LogResult struct {
	LogPath      string   `json:"log_path"`
	Exists       bool     `json:"exists"`
	NextCursor   string   `json:"next_cursor"`
	Truncated    bool     `json:"truncated"`
	TotalMatched int      `json:"total_matched"`
	Lines        []string `json:"lines"`
}

type LogReader struct {
	Path string
}

func NewLogReader(explicitPath string) *LogReader {
	p := strings.TrimSpace(explicitPath)
	if p == "" {
		p = ResolveDefaultLogPath()
	}
	return &LogReader{Path: p}
}

func ResolveDefaultLogPath() string {
	if override := strings.TrimSpace(os.Getenv("STS2_LOG_PATH")); override != "" {
		return override
	}
	home, err := os.UserHomeDir()
	if err != nil {
		home = "."
	}
	switch runtime.GOOS {
	case "darwin":
		return filepath.Join(home, "Library", "Application Support", "SlayTheSpire2", "logs", "godot.log")
	case "windows":
		if appData := strings.TrimSpace(os.Getenv("APPDATA")); appData != "" {
			return filepath.Join(appData, "SlayTheSpire2", "logs", "godot.log")
		}
		return filepath.Join(home, "AppData", "Roaming", "SlayTheSpire2", "logs", "godot.log")
	default:
		return filepath.Join(home, ".local", "share", "SlayTheSpire2", "logs", "godot.log")
	}
}

func (r *LogReader) Read(query LogQuery) (*LogResult, error) {
	maxLines := query.MaxLines
	if maxLines <= 0 {
		maxLines = DefaultMaxLogLines
	}
	if maxLines > MaxAllowedLogLines {
		maxLines = MaxAllowedLogLines
	}

	var re *regexp.Regexp
	if strings.TrimSpace(query.Regex) != "" {
		compiled, err := regexp.Compile(query.Regex)
		if err != nil {
			return nil, fmt.Errorf("invalid regex %q: %w", query.Regex, err)
		}
		re = compiled
	}

	levelPrefix := normalizeLevelFilter(query.LevelFilter)

	info, err := os.Stat(r.Path)
	if os.IsNotExist(err) {
		return &LogResult{
			LogPath:    r.Path,
			Exists:     false,
			NextCursor: "0",
			Lines:      []string{},
		}, nil
	}
	if err != nil {
		return nil, err
	}

	fileSize := info.Size()
	f, err := os.Open(r.Path)
	if err != nil {
		return nil, err
	}
	defer f.Close()

	var offset int64
	truncated := false
	tailMode := strings.TrimSpace(query.SinceCursor) == ""

	if tailMode {
		if fileSize > TailScanLimitBytes {
			offset = fileSize - TailScanLimitBytes
		}
	} else {
		parsed, err := strconv.ParseInt(strings.TrimSpace(query.SinceCursor), 10, 64)
		if err != nil || parsed < 0 {
			return nil, fmt.Errorf("invalid since_cursor %q: expected non-negative byte offset", query.SinceCursor)
		}
		if parsed > fileSize {
			offset = 0
			truncated = true
		} else {
			offset = parsed
		}
	}

	if offset > 0 {
		if _, err := f.Seek(offset, io.SeekStart); err != nil {
			return nil, err
		}
	}

	raw, err := io.ReadAll(f)
	if err != nil {
		return nil, err
	}

	var nextCursor int64
	var content []byte

	if tailMode {
		nextCursor = fileSize
		content = raw
		if offset > 0 {
			// Drop partial first line when seeking mid-file in tail mode.
			if nl := bytes.IndexByte(content, '\n'); nl >= 0 {
				content = content[nl+1:]
			}
		}
	} else {
		// Only advance cursor past complete newline-terminated lines so concurrent writes aren't split.
		lastNewline := bytes.LastIndexByte(raw, '\n')
		if lastNewline < 0 {
			return &LogResult{
				LogPath:    r.Path,
				Exists:     true,
				NextCursor: strconv.FormatInt(offset, 10),
				Truncated:  truncated,
				Lines:      []string{},
			}, nil
		}
		content = raw[:lastNewline+1]
		nextCursor = offset + int64(lastNewline+1)
	}

	allLines := splitLines(string(content))
	matched := make([]string, 0, len(allLines))
	for _, line := range allLines {
		if levelPrefix != "" && !matchesLevel(line, levelPrefix) {
			continue
		}
		if re != nil && !re.MatchString(line) {
			continue
		}
		matched = append(matched, line)
	}

	totalMatched := len(matched)
	if len(matched) > maxLines {
		matched = matched[len(matched)-maxLines:]
	}

	return &LogResult{
		LogPath:      r.Path,
		Exists:       true,
		NextCursor:   strconv.FormatInt(nextCursor, 10),
		Truncated:    truncated,
		TotalMatched: totalMatched,
		Lines:        matched,
	}, nil
}

func splitLines(s string) []string {
	s = strings.ReplaceAll(s, "\r\n", "\n")
	s = strings.TrimSuffix(s, "\n")
	if s == "" {
		return nil
	}
	return strings.Split(s, "\n")
}

func normalizeLevelFilter(raw string) string {
	switch strings.ToUpper(strings.TrimSpace(raw)) {
	case "":
		return ""
	case "INFO", "WARN", "WARNING", "ERROR", "ERR":
		if strings.HasPrefix(strings.ToUpper(strings.TrimSpace(raw)), "WARN") {
			return "[WARN]"
		}
		if strings.HasPrefix(strings.ToUpper(strings.TrimSpace(raw)), "ERR") {
			return "[ERROR]"
		}
		return "[INFO]"
	default:
		return "[" + strings.ToUpper(strings.TrimSpace(raw)) + "]"
	}
}

func matchesLevel(line string, bracketLevel string) bool {
	if strings.Contains(line, bracketLevel) {
		return true
	}
	if bracketLevel == "[ERROR]" && (strings.Contains(line, "ERROR:") || strings.Contains(line, "SCRIPT ERROR:")) {
		return true
	}
	return false
}
