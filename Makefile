# Slay the Spire 2 Mods - Top-level Makefile
#
# Mods are auto-detected from top-level directories containing a .csproj file.
# Adding a new mod directory requires no changes to this Makefile.

.DEFAULT_GOAL := help

CONFIGURATION ?= Release
STS2_GAME_DIR ?=

ifneq ($(strip $(STS2_GAME_DIR)),)
export STS2_GAME_DIR
DOTNET_GAME_DIR_ARG := -p:Sts2GameDir="$(STS2_GAME_DIR)"
else
DOTNET_GAME_DIR_ARG :=
endif

# Auto-detect mods from top-level directories that contain a .csproj file
MODS := $(sort $(patsubst %/,%,$(dir $(wildcard */*.csproj))))

BUILD_TARGETS         := $(addprefix build-,$(MODS))
DEPLOY_TARGETS        := $(addprefix deploy-,$(MODS))
HOT_DEPLOY_TARGETS    := $(addprefix hot-deploy-,$(MODS))
HOT_WATCH_TARGETS     := $(addprefix hot-watch-,$(MODS))
HOT_DISABLE_TARGETS   := $(addprefix hot-disable-,$(MODS))
STEAM_PREPARE_TARGETS := $(addprefix steam-prepare-,$(MODS))
STEAM_UPLOAD_TARGETS  := $(addprefix steam-upload-,$(MODS))
STEAM_STATUS_TARGETS  := $(addprefix steam-status-,$(MODS))

.PHONY: help list versions \
        build build-all $(BUILD_TARGETS) \
        deploy deploy-all $(DEPLOY_TARGETS) \
        dev-install hot-install \
        hot-deploy hot-deploy-all $(HOT_DEPLOY_TARGETS) \
        hot-watch $(HOT_WATCH_TARGETS) \
        hot-disable hot-disable-all $(HOT_DISABLE_TARGETS) \
        steam-prepare $(STEAM_PREPARE_TARGETS) \
        steam-upload $(STEAM_UPLOAD_TARGETS) \
        steam-status $(STEAM_STATUS_TARGETS) \
        bump bump-all \
        mcp-build mcp-build-server mcp-test mcp-install mcp-hot-deploy \
        mcp-run mcp-play mcp-verify mcp-run-play mcp-run-verify \
        mcp-verify-mods mcp-verify-mods-unit

define REQUIRE_MOD
	@if [ -z "$(MOD)" ]; then \
		echo "Error: MOD is required. Example: make $@ MOD=$(firstword $(MODS))" >&2; \
		echo "Detected mods: $(MODS)" >&2; \
		exit 1; \
	fi; \
	case " $(MODS) " in \
		*" $(MOD) "*) ;; \
		*) \
			echo "Error: Unknown mod '$(MOD)'." >&2; \
			echo "Detected mods: $(MODS)" >&2; \
			exit 1; \
			;; \
	esac
endef

help:
	@echo "Slay the Spire 2 Mods"
	@echo ""
	@echo "Detected mods:"
	@for m in $(MODS); do echo "  - $$m"; done
	@echo ""
	@echo "Targets (use either <target>-<mod> or <target> MOD=<mod>):"
	@echo "  build-<mod>           Build and test a mod without deploying"
	@echo "  deploy-<mod>          Build, test, and deploy a mod to the local STS2 mods directory"
	@echo "  hot-deploy-<mod>      Build and hot-reload a mod in a running game (via Sts2DevTools)"
	@echo "  hot-watch-<mod>       Watch a mod's sources and hot-reload automatically on save"
	@echo "  hot-disable-<mod>     Remove a mod from Sts2DevTools/dev-mods/"
	@echo "  steam-prepare-<mod>   Prepare/stage a Steam Workshop release for a mod"
	@echo "  steam-upload-<mod>    Prepare and upload a mod to Steam Workshop"
	@echo "  steam-status-<mod>    Check Steam Workshop review status via ModUploader"
	@echo ""
	@echo "Generic & aggregate targets:"
	@echo "  build MOD=<mod>           Same as build-<mod>"
	@echo "  deploy MOD=<mod>          Same as deploy-<mod>"
	@echo "  dev-install               Build and install the Sts2DevTools mod (alias: hot-install)"
	@echo "  hot-deploy MOD=<mod>      Same as hot-deploy-<mod>"
	@echo "  hot-deploy-all            Hot-deploy all detected mods to dev-mods/"
	@echo "  hot-watch MOD=<mod>       Same as hot-watch-<mod>"
	@echo "  hot-disable MOD=<mod>     Same as hot-disable-<mod>"
	@echo "  hot-disable-all           Remove all mods from dev-mods/"
	@echo "  steam-prepare MOD=<mod>   Same as steam-prepare-<mod>"
	@echo "  steam-upload MOD=<mod>    Same as steam-upload-<mod>"
	@echo "  steam-status MOD=<mod>    Same as steam-status-<mod>"
	@echo "  build-all                 Build and test all detected mods without deploying"
	@echo "  deploy-all                Build, test, and deploy all detected mods"
	@echo "  bump BUMP=<spec> MODS='...' Bump SemVer version for one or more mods (also accepts MOD=<mod>)"
	@echo "  bump-all BUMP=<spec>      Bump SemVer version for all detected mods"
	@echo "  versions                  Show current versions of all detected mods"
	@echo "  list                      Print auto-detected mod names"
	@echo "  mcp-build                 Build Sts2McpBridge (.NET 9), tests, and sts2-mcp (Go)"
	@echo "  mcp-test                  Run C# bridge/reflection tests and Go server tests"
	@echo "  mcp-install               Deploy Sts2McpBridge to mods/ and install sts2-mcp binary"
	@echo "  mcp-hot-deploy            Hot-deploy Sts2McpBridge to Sts2DevTools/dev-mods/"
	@echo "  mcp-play                  Run sts2-mcp in fair-play HTTP mode (alias: mcp-run-play, default 127.0.0.1:49101)"
	@echo "  mcp-verify                Run sts2-mcp in Profile-3 verify HTTP mode (alias: mcp-run-verify, default 127.0.0.1:49102)"
	@echo "  mcp-run                   Run sts2-mcp using MCP_MODE=$(MCP_MODE) (play|verify)"
	@echo "  mcp-verify-mods           Run Profile-3 automated mod verification suites"
	@echo "  mcp-verify-mods-unit      Run offline unit tests for verify-suite MCP client"
	@echo ""
	@echo "Variables:"
	@echo "  CONFIGURATION=$(CONFIGURATION)  Build configuration (Release or Debug)"
	@echo "  STS2_GAME_DIR=...      Optional override for Slay the Spire 2 install path"
	@echo "  BUMP=...               SemVer bump kind (major|minor|patch|pre*|prerelease) or explicit X.Y.Z"
	@echo "  NOTE=...               Optional Steam Workshop changeNote for bump targets"
	@echo "  DRY_RUN=1              Preview version bump without modifying files"
	@echo "  MCP_MODE=$(MCP_MODE)         Mode for make mcp-run (play or verify)"
	@echo "  MCP_HTTP_ADDR=...      Override HTTP listen addr (defaults: play=127.0.0.1:49101, verify=127.0.0.1:49102)"
	@echo "  MCP_STDIO=1            Use stdio transport instead of HTTP for mcp-play/mcp-verify/mcp-run"

list:
	@for m in $(MODS); do echo "$$m"; done

versions:
	@python3 scripts/bump-version.py --list

# ------------------------------------------------------------------------------
# 1. Build and test a mod without deploying
# ------------------------------------------------------------------------------
build:
	$(REQUIRE_MOD)
	@$(MAKE) --no-print-directory build-$(MOD)

build-all: $(BUILD_TARGETS)

$(BUILD_TARGETS): build-%:
	@set -eu; \
	MOD_DIR="$*"; \
	MOD_CSPROJ=""; \
	for f in "$$MOD_DIR"/*.csproj; do \
		if [ -f "$$f" ]; then \
			MOD_CSPROJ="$$f"; \
			break; \
		fi; \
	done; \
	if [ -z "$$MOD_CSPROJ" ]; then \
		echo "Error: No top-level .csproj found in $$MOD_DIR/" >&2; \
		exit 1; \
	fi; \
	echo "==> Building $$MOD_DIR ($$MOD_CSPROJ, $(CONFIGURATION), DeployToMods=false)..."; \
	dotnet build "$$MOD_CSPROJ" -c "$(CONFIGURATION)" -p:DeployToMods=false $(DOTNET_GAME_DIR_ARG); \
	FOUND_TESTS=0; \
	for proj in $$(find "$$MOD_DIR" -mindepth 2 -name '*.csproj' \
		-not -path '*/bin/*' -not -path '*/obj/*' | sort); do \
		if grep -qE '<IsTestProject>[[:space:]]*true[[:space:]]*</IsTestProject>|Microsoft\.NET\.Test\.Sdk' "$$proj"; then \
			FOUND_TESTS=1; \
			echo "==> Running dotnet test on $$proj ($(CONFIGURATION))..."; \
			dotnet test "$$proj" -c "$(CONFIGURATION)" -p:DeployToMods=false $(DOTNET_GAME_DIR_ARG); \
		elif grep -qE '<OutputType>[[:space:]]*Exe[[:space:]]*</OutputType>' "$$proj"; then \
			case "$$proj" in \
				*/tests/*|*/Tests/*|*Test*.csproj|*Tests*.csproj) \
					FOUND_TESTS=1; \
					echo "==> Running test runner $$proj ($(CONFIGURATION))..."; \
					dotnet run --project "$$proj" -c "$(CONFIGURATION)" -p:DeployToMods=false $(DOTNET_GAME_DIR_ARG); \
					;; \
			esac; \
		fi; \
	done; \
	if [ "$$FOUND_TESTS" -eq 0 ]; then \
		echo "==> No test projects found for $$MOD_DIR; skipping tests."; \
	fi

# ------------------------------------------------------------------------------
# 2. Build and test a mod and deploy it to the local mods directory
# ------------------------------------------------------------------------------
deploy:
	$(REQUIRE_MOD)
	@$(MAKE) --no-print-directory deploy-$(MOD)

deploy-all: $(DEPLOY_TARGETS)

$(DEPLOY_TARGETS): deploy-%: build-%
	@set -eu; \
	MOD_DIR="$*"; \
	MOD_CSPROJ=""; \
	for f in "$$MOD_DIR"/*.csproj; do \
		if [ -f "$$f" ]; then \
			MOD_CSPROJ="$$f"; \
			break; \
		fi; \
	done; \
	echo "==> Deploying $$MOD_DIR ($$MOD_CSPROJ, $(CONFIGURATION))..."; \
	sh scripts/hot-deploy.sh "$$MOD_DIR" "$(CONFIGURATION)" --disable >/dev/null 2>&1 || true; \
	dotnet build "$$MOD_CSPROJ" -c "$(CONFIGURATION)" -p:DeployToMods=true --no-restore $(DOTNET_GAME_DIR_ARG)

# ------------------------------------------------------------------------------
# 2b. Developer tools & live hot-reload workflow (via tools/sts2-dev-tools)
# ------------------------------------------------------------------------------
dev-install:
	@echo "==> Building and installing Sts2DevTools ($(CONFIGURATION))..."
	@dotnet build tools/sts2-dev-tools/Sts2DevTools.csproj -c "$(CONFIGURATION)" -p:DeployToMods=true $(DOTNET_GAME_DIR_ARG)

hot-install: dev-install

hot-deploy:
	$(REQUIRE_MOD)
	@$(MAKE) --no-print-directory hot-deploy-$(MOD)

hot-deploy-all: $(HOT_DEPLOY_TARGETS)

$(HOT_DEPLOY_TARGETS): hot-deploy-%:
	@sh scripts/hot-deploy.sh "$*" "$(CONFIGURATION)"

hot-watch:
	$(REQUIRE_MOD)
	@$(MAKE) --no-print-directory hot-watch-$(MOD)

$(HOT_WATCH_TARGETS): hot-watch-%:
	@sh scripts/hot-watch.sh "$*" "$(CONFIGURATION)"

hot-disable:
	$(REQUIRE_MOD)
	@$(MAKE) --no-print-directory hot-disable-$(MOD)

hot-disable-all: $(HOT_DISABLE_TARGETS)

$(HOT_DISABLE_TARGETS): hot-disable-%:
	@sh scripts/hot-deploy.sh "$*" "$(CONFIGURATION)" --disable

# ------------------------------------------------------------------------------
# 3. Prepare a Steam Workshop release for a mod
# ------------------------------------------------------------------------------
steam-prepare:
	$(REQUIRE_MOD)
	@$(MAKE) --no-print-directory steam-prepare-$(MOD)

$(STEAM_PREPARE_TARGETS): steam-prepare-%:
	@CONFIGURATION="$(CONFIGURATION)" sh scripts/steam-upload.sh "$*" --stage-only

# ------------------------------------------------------------------------------
# 4. Upload a mod to Steam Workshop
# ------------------------------------------------------------------------------
steam-upload:
	$(REQUIRE_MOD)
	@$(MAKE) --no-print-directory steam-upload-$(MOD)

$(STEAM_UPLOAD_TARGETS): steam-upload-%:
	@CONFIGURATION="$(CONFIGURATION)" sh scripts/steam-upload.sh "$*"

# ------------------------------------------------------------------------------
# 4b. Check Steam Workshop review status for a mod
# ------------------------------------------------------------------------------
steam-status:
	$(REQUIRE_MOD)
	@$(MAKE) --no-print-directory steam-status-$(MOD)

$(STEAM_STATUS_TARGETS): steam-status-%:
	@CONFIGURATION="$(CONFIGURATION)" sh scripts/steam-upload.sh "$*" --status

# ------------------------------------------------------------------------------
# 5. Bump SemVer versions across manifests, .csproj files, and workshop metadata
# ------------------------------------------------------------------------------
BUMP_EXTRA_ARGS := $(if $(PREID),--preid "$(PREID)",) \
                   $(if $(NOTE),--change-note "$(NOTE)",) \
                   $(if $(filter 1 true yes,$(DRY_RUN)),--dry-run,) \
                   $(if $(filter 1 true yes,$(NO_WORKSHOP)),--no-workshop,) \
                   $(if $(filter 1 true yes,$(FORCE)),--force,)

bump:
	@if [ -z "$(BUMP)" ]; then \
		echo "Error: BUMP is required. Example: make bump BUMP=patch MODS='run-history-plus run-resumer'" >&2; \
		exit 1; \
	fi; \
	TARGETS="$(strip $(if $(MODS),$(MODS),$(MOD)))"; \
	if [ -z "$$TARGETS" ]; then \
		echo "Error: MODS or MOD is required (or use 'make bump-all BUMP=$(BUMP)')." >&2; \
		exit 1; \
	fi; \
	python3 scripts/bump-version.py $(BUMP_EXTRA_ARGS) "$(BUMP)" $$TARGETS

bump-all:
	@if [ -z "$(BUMP)" ]; then \
		echo "Error: BUMP is required. Example: make bump-all BUMP=patch" >&2; \
		exit 1; \
	fi; \
	python3 scripts/bump-version.py $(BUMP_EXTRA_ARGS) "$(BUMP)" --all

# ------------------------------------------------------------------------------
# 6. STS2 MCP Server & Bridge (tools/sts2-mcp — excluded from MODS auto-detect)
# ------------------------------------------------------------------------------
MCP_DIR              := tools/sts2-mcp
MCP_BRIDGE_PROJ      := $(MCP_DIR)/bridge/Sts2McpBridge.csproj
MCP_TESTS_PROJ       := $(MCP_DIR)/bridge-tests/Sts2McpBridge.Tests.csproj
MCP_SERVER_DIR       := $(MCP_DIR)/server
MCP_BIN              := $(MCP_SERVER_DIR)/bin/sts2-mcp
MCP_INSTALL_BIN      ?= $(HOME)/.local/bin/sts2-mcp
MCP_MODE             ?= play
MCP_HTTP_ADDR        ?=
MCP_PLAY_HTTP_ADDR   ?= 127.0.0.1:49101
MCP_VERIFY_HTTP_ADDR ?= 127.0.0.1:49102
MCP_STDIO            ?= 0
MCP_ARGS             ?=

MCP_PLAY_TRANSPORT_ARGS   := $(if $(filter 1 true yes,$(MCP_STDIO)),,--http "$(or $(MCP_HTTP_ADDR),$(MCP_PLAY_HTTP_ADDR))")
MCP_VERIFY_TRANSPORT_ARGS := $(if $(filter 1 true yes,$(MCP_STDIO)),,--http "$(or $(MCP_HTTP_ADDR),$(MCP_VERIFY_HTTP_ADDR))")

mcp-build-server:
	@echo "==> Building sts2-mcp Go server..."
	@mkdir -p "$(MCP_SERVER_DIR)/bin"
	@cd "$(MCP_SERVER_DIR)" && go build -o bin/sts2-mcp ./cmd/sts2-mcp

mcp-build: mcp-build-server
	@echo "==> Building Sts2McpBridge ($(CONFIGURATION))..."
	@dotnet build "$(MCP_BRIDGE_PROJ)" -c "$(CONFIGURATION)" -p:DeployToMods=false $(DOTNET_GAME_DIR_ARG)
	@echo "==> Building Sts2McpBridge.Tests ($(CONFIGURATION))..."
	@dotnet build "$(MCP_TESTS_PROJ)" -c "$(CONFIGURATION)" -p:DeployToMods=false $(DOTNET_GAME_DIR_ARG)

mcp-test:
	@echo "==> Running Sts2McpBridge.Tests ($(CONFIGURATION))..."
	@dotnet test "$(MCP_TESTS_PROJ)" -c "$(CONFIGURATION)" -p:DeployToMods=false $(DOTNET_GAME_DIR_ARG)
	@echo "==> Running sts2-mcp Go tests..."
	@cd "$(MCP_SERVER_DIR)" && go test -count=1 ./...

mcp-install: mcp-build
	@echo "==> Deploying Sts2McpBridge to local STS2 mods directory..."
	@sh scripts/hot-deploy.sh "$(MCP_DIR)/bridge" "$(CONFIGURATION)" --disable >/dev/null 2>&1 || true
	@dotnet build "$(MCP_BRIDGE_PROJ)" -c "$(CONFIGURATION)" -p:DeployToMods=true --no-restore $(DOTNET_GAME_DIR_ARG)
	@echo "==> Installing sts2-mcp binary to $(MCP_INSTALL_BIN)..."
	@mkdir -p "$(dir $(MCP_INSTALL_BIN))"
	@cp "$(MCP_BIN)" "$(MCP_INSTALL_BIN).tmp"
	@chmod 755 "$(MCP_INSTALL_BIN).tmp"
	@mv "$(MCP_INSTALL_BIN).tmp" "$(MCP_INSTALL_BIN)"

mcp-hot-deploy:
	@sh scripts/hot-deploy.sh "$(MCP_DIR)/bridge" "$(CONFIGURATION)"

mcp-play: mcp-run-play

mcp-verify: mcp-run-verify

mcp-run:
	@case "$(MCP_MODE)" in \
		play|verify) $(MAKE) --no-print-directory mcp-run-$(MCP_MODE) ;; \
		*) echo "Error: MCP_MODE must be 'play' or 'verify' (got '$(MCP_MODE)')." >&2; exit 1 ;; \
	esac

mcp-run-play: mcp-build-server
	@"$(MCP_BIN)" --mode play $(MCP_PLAY_TRANSPORT_ARGS) $(MCP_ARGS)

mcp-run-verify: mcp-build-server
	@"$(MCP_BIN)" --mode verify $(MCP_VERIFY_TRANSPORT_ARGS) $(MCP_ARGS)

mcp-verify-mods-unit:
	@python3 tools/sts2-mcp/verify-suite/run_suite.py --offline -v

mcp-verify-mods: mcp-install
	@python3 tools/sts2-mcp/verify-suite/run_suite.py $(if $(VERIFY_MODS),--mods $(VERIFY_MODS),) -v
