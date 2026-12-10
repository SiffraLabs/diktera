"""Cross-platform application data, cache, and dictionary paths for DiktoFlow."""

from __future__ import annotations

import os
import sys
from pathlib import Path

APP_NAME = "DiktoFlow"


def get_config_dir() -> Path:
    """Return user config directory (%APPDATA%\\DiktoFlow on Windows, ~/.config/diktoflow on Linux/macOS)."""
    if env_dir := os.environ.get("DIKTOFLOW_CONFIG_DIR"):
        return Path(env_dir)
    if sys.platform == "win32":
        appdata = os.environ.get("APPDATA")
        base = Path(appdata) if appdata else Path.home() / "AppData" / "Roaming"
        return base / APP_NAME
    xdg = os.environ.get("XDG_CONFIG_HOME")
    base = Path(xdg) if xdg else Path.home() / ".config"
    return base / "diktoflow"


def get_cache_dir() -> Path:
    """Return model cache directory (%LOCALAPPDATA%\\DiktoFlow\\models on Windows)."""
    if env_dir := os.environ.get("DIKTOFLOW_CACHE_DIR"):
        return Path(env_dir)
    if sys.platform == "win32":
        local_appdata = os.environ.get("LOCALAPPDATA")
        base = Path(local_appdata) if local_appdata else Path.home() / "AppData" / "Local"
        return base / APP_NAME / "models"
    xdg = os.environ.get("XDG_CACHE_HOME")
    base = Path(xdg) if xdg else Path.home() / ".cache"
    return base / "diktoflow" / "models"


def get_replacements_path(override: str | Path | None = None) -> Path:
    """Return the path to the hot-reloaded custom dictionary (replacements.json)."""
    if override:
        return Path(override)
    if env_path := os.environ.get("DIKTOFLOW_REPLACEMENTS"):
        return Path(env_path)
    return get_config_dir() / "replacements.json"
