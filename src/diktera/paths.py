"""Cross-platform application data, cache, and dictionary paths for Diktera."""

from __future__ import annotations

import os
import sys
from pathlib import Path

APP_NAME = "Diktera"
LEGACY_APP_NAME = "DiktoFlow"  # namnet före 0.2.0


def get_config_dir() -> Path:
    """Return user config directory (%APPDATA%\\Diktera on Windows, ~/.config/diktera on Linux/macOS)."""
    if env_dir := os.environ.get("DIKTERA_CONFIG_DIR"):
        return Path(env_dir)
    if sys.platform == "win32":
        appdata = os.environ.get("APPDATA")
        base = Path(appdata) if appdata else Path.home() / "AppData" / "Roaming"
        return base / APP_NAME
    xdg = os.environ.get("XDG_CONFIG_HOME")
    base = Path(xdg) if xdg else Path.home() / ".config"
    return base / "diktera"


def get_cache_dir() -> Path:
    """Return model cache directory (%LOCALAPPDATA%\\Diktera\\models on Windows)."""
    if env_dir := os.environ.get("DIKTERA_CACHE_DIR"):
        return Path(env_dir)
    if sys.platform == "win32":
        local_appdata = os.environ.get("LOCALAPPDATA")
        base = Path(local_appdata) if local_appdata else Path.home() / "AppData" / "Local"
        return _adopt_legacy(base / LEGACY_APP_NAME / "models", base / APP_NAME / "models")
    xdg = os.environ.get("XDG_CACHE_HOME")
    base = Path(xdg) if xdg else Path.home() / ".cache"
    return base / "diktera" / "models"


def _adopt_legacy(old: Path, new: Path) -> Path:
    """Flytta språkmodellen från DiktoFlow-mappen, så att den inte laddas ner igen (cirka 630 MB)."""
    if new.exists() or not old.is_dir():
        return new
    try:
        new.parent.mkdir(parents=True, exist_ok=True)
        old.rename(new)
        return new
    except OSError:
        return old


def get_replacements_path(override: str | Path | None = None) -> Path:
    """Return the path to the hot-reloaded custom dictionary (replacements.json)."""
    if override:
        return Path(override)
    if env_path := os.environ.get("DIKTERA_REPLACEMENTS"):
        return Path(env_path)
    return get_config_dir() / "replacements.json"
