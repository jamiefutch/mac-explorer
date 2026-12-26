#!/usr/bin/env bash

require_tool() {
  if ! command -v "$1" >/dev/null 2>&1; then
    echo "Error: Required tool '$1' is not installed." >&2
    return 127
  fi
}

bundle_version() {
  local bundle="$1" version
  if [ ! -x "$bundle/Contents/MacOS/MacExplorer" ]; then
    echo "Error: Missing executable in $bundle." >&2
    return 1
  fi
  if ! version=$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" "$bundle/Contents/Info.plist"); then
    echo "Error: Unable to read bundle version from $bundle." >&2
    return 1
  fi
  if [[ ! "$version" =~ ^[0-9]+(\.[0-9]+){0,2}$ ]]; then
    echo "Error: Invalid bundle version '$version' in $bundle." >&2
    return 1
  fi
  printf '%s\n' "$version"
}

stop_application() {
  local executable="$1/Contents/MacOS/MacExplorer" processes pid command attempt
  if ! processes="$(ps -axww -o pid=,comm=)"; then
    echo "Error: Unable to enumerate running applications; installation cancelled." >&2
    return 1
  fi
  while read -r pid command; do
    [ "$command" = "$executable" ] || continue
    [[ "$pid" =~ ^[0-9]+$ ]] || continue
    echo "Stopping MacExplorer PID $pid at $executable..."
    # Recheck identity before each signal in case the process exited or the PID was reused.
    command="$(ps -ww -p "$pid" -o comm=)" || continue
    [ "$command" = "$executable" ] || continue
    if ! kill -TERM "$pid"; then
      if kill -0 "$pid" 2>/dev/null; then
        echo "Error: Unable to stop MacExplorer PID $pid." >&2
        return 1
      fi
    fi
    for attempt in {1..10}; do
      command="$(ps -ww -p "$pid" -o comm=)" || break
      [ "$command" = "$executable" ] || break
      sleep 0.5
    done
    command="$(ps -ww -p "$pid" -o comm=)" || continue
    [ "$command" = "$executable" ] || continue
    if ! kill -KILL "$pid"; then
      if kill -0 "$pid" 2>/dev/null; then
        echo "Error: Unable to terminate MacExplorer PID $pid." >&2
        return 1
      fi
    fi
    for attempt in {1..10}; do
      command="$(ps -ww -p "$pid" -o comm=)" || break
      [ "$command" = "$executable" ] || break
      sleep 0.5
    done
    command="$(ps -ww -p "$pid" -o comm=)" || continue
    if [ "$command" = "$executable" ]; then
      echo "Error: MacExplorer PID $pid is still running; installation cancelled." >&2
      return 1
    fi
  done <<< "$processes"
}

register_application() {
  local bundle="$1" attributes
  if attributes="$(xattr "$bundle")"; then
    case $'\n'"$attributes"$'\n' in
      *$'\ncom.apple.quarantine\n'*)
        if ! xattr -dr com.apple.quarantine "$bundle"; then
          echo "Warning: Installed $bundle, but could not clear quarantine." >&2
        fi
        ;;
    esac
  else
    echo "Warning: Installed $bundle, but could not inspect quarantine attributes." >&2
  fi
  if ! /System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister -f "$bundle"; then
    echo "Warning: Installed $bundle, but LaunchServices registration failed." >&2
  fi
}

project_version() {
  local version
  version="$(sed -n 's|.*<Version>[[:space:]]*\([^<[:space:]]*\)[[:space:]]*</Version>.*|\1|p' "$1" | head -n 1)"
  if [ -z "$version" ]; then
    echo "Error: Unable to read <Version> from $1." >&2
    return 1
  fi
  printf '%s\n' "$version"
}

remove_application() {
  [ -e "$1" ] || [ -L "$1" ] || return 0
  /System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister -u "$1" || true
  if rm -rf "$1"; then
    echo "Removed existing installation: $1"
  else
    echo "Warning: Unable to remove existing installation at $1." >&2
  fi
}

require_identity() {
  local identities
  require_tool security || return
  identities="$(security find-identity -v)" || return
  if ! grep -Fq -- "$1" <<< "$identities"; then
    echo "Error: Signing identity '$1' was not found in the keychain." >&2
    return 1
  fi
}
