#!/usr/bin/env python3
# MAUI Designer - fake IDE host for end-to-end testing of the designer process.
# Copyright (C) the MAUI Designer contributors. Licensed under the GNU General Public
# License v3.0 (see LICENSE.md in the repository root).
"""Fake IDE host for the MAUI Designer (docs/PROTOCOL.md), python3 stdlib only.

Acts as the host side of the protocol: listens on a Unix domain socket, launches the
designer executable with --designer-socket/--designer-file, loads a page, drives a
few commands and checks the replies. Exits 0 when every check passes.

Example:
  python3 tools/fake_host.py \
      --designer "src/MauiDesigner.App/bin/Debug/net10.0-maccatalyst/maccatalyst-arm64/MAUI Designer.app/Contents/MacOS/MauiDesigner" \
      --xaml samples/Pages/ComplexToolkitPage.xaml --screenshot /tmp/designer.png
"""

import argparse
import json
import os
import queue
import re
import secrets
import socket
import subprocess
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.request
from xml.etree import ElementTree

DEFAULT_TIMEOUT = 30.0
MAX_SOCKET_PATH = 100
# Debug builds embed the Microsoft.Maui.DevFlow agent, which renders the app's own window.
# Hosted designers start it only when MAUI_DESIGNER_DEVFLOW_PORT is set. Taps and other
# changes need a mutation lease, which the agent grants to whoever claims it.
DEVFLOW_PORT = int(os.environ.get("FAKE_HOST_DEVFLOW_PORT", "9323"))
DEVFLOW_URL = f"http://localhost:{DEVFLOW_PORT}/api/v1"
DEVFLOW_SCREENSHOT_URL = f"{DEVFLOW_URL}/ui/screenshot"
DEVFLOW_LEASE = "fake-host"


class CheckFailed(Exception):
    pass


def log(direction, message):
    shown = dict(message)
    for key in ("xaml",):
        if isinstance(shown.get(key), str) and len(shown[key]) > 80:
            shown[key] = shown[key][:77].replace("\n", " ") + "..."
    for key in ("toolboxItems", "hierarchyItems"):
        if isinstance(shown.get(key), list):
            shown[key] = f"<{len(shown[key])} items>"
    if isinstance(shown.get("selection"), dict):
        selection = shown["selection"]
        shown["selection"] = {
            "selectionCount": selection.get("selectionCount"),
            "elementId": selection.get("elementId"),
            "displayName": selection.get("displayName"),
            "properties": f"<{len(selection.get('properties') or [])} properties>",
            "canUndo": selection.get("canUndo"),
        }
    shown = {key: value for key, value in shown.items() if value is not None}
    print(f"{time.strftime('%H:%M:%S')} {direction} {json.dumps(shown, ensure_ascii=False)}", flush=True)


def socket_path():
    for directory in (tempfile.gettempdir(), "/tmp"):
        path = os.path.join(directory, f"mauid-{secrets.token_hex(4)}.sock")
        if len(path.encode()) < MAX_SOCKET_PATH:
            return path
    raise RuntimeError("No temp directory yields a short enough socket path.")


class Connection:
    """One accepted designer connection with a background line reader."""

    def __init__(self, sock):
        self.sock = sock
        self.messages = queue.Queue()
        self.closed = threading.Event()
        threading.Thread(target=self._read, daemon=True).start()

    def _read(self):
        buffer = b""
        try:
            while True:
                chunk = self.sock.recv(65536)
                if not chunk:
                    break
                buffer += chunk
                while b"\n" in buffer:
                    line, buffer = buffer.split(b"\n", 1)
                    line = line.strip()
                    if not line:
                        continue
                    message = json.loads(line.decode("utf-8"))
                    log("<-", message)
                    self.messages.put(message)
        except OSError:
            pass
        finally:
            self.closed.set()

    def send(self, message):
        log("->", message)
        self.sock.sendall((json.dumps(message) + "\n").encode("utf-8"))

    def expect(self, predicate, description, timeout=DEFAULT_TIMEOUT):
        """Returns the first message matching predicate; other messages are dropped."""
        deadline = time.monotonic() + timeout
        while True:
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                raise CheckFailed(f"timed out waiting for {description}")
            try:
                message = self.messages.get(timeout=remaining)
            except queue.Empty:
                raise CheckFailed(f"timed out waiting for {description}") from None
            if predicate(message):
                return message

    def drain(self, seconds):
        """Collects all messages that arrive within the given time."""
        collected = []
        deadline = time.monotonic() + seconds
        while (remaining := deadline - time.monotonic()) > 0:
            try:
                collected.append(self.messages.get(timeout=remaining))
            except queue.Empty:
                break
        return collected

    def close(self):
        try:
            self.sock.shutdown(socket.SHUT_RDWR)
        except OSError:
            pass
        self.sock.close()


def of_type(message_type):
    return lambda message: message.get("type") == message_type


def check(condition, description):
    if not condition:
        raise CheckFailed(description)
    print(f"  ok: {description}", flush=True)


def handshake(server, xaml, file_name, timeout):
    server.settimeout(timeout)
    try:
        sock, _ = server.accept()
    except socket.timeout:
        raise CheckFailed("the designer did not connect to the socket") from None
    sock.settimeout(None)
    connection = Connection(sock)
    connection.expect(of_type("designer.ready"), "designer.ready", timeout)
    connection.expect(of_type("manifests.request"), "manifests.request", timeout)
    connection.send({"type": "host.ready", "host": "fake-host", "fileName": file_name})
    connection.send({"type": "document.load", "xaml": xaml, "fileName": file_name})
    connection.send({
        "type": "manifests.push",
        "target": "net10.0-maccatalyst",
        "manifests": [],
        "assemblies": [],
        "startupMethods": [],
        "diagnostics": [],
    })
    return connection


def fixture_controls(directory, target):
    """manifests.push body for the DesignerFixture.Controls test package."""
    directory = os.path.abspath(directory)
    return {
        "type": "manifests.push",
        "target": target,
        "manifests": [{"package": "DesignerFixture.Controls",
                       "xmlns": {"uri": "clr-namespace:DesignerFixture.Controls;assembly=DesignerFixture.Controls"}}],
        "assemblies": [
            {"path": os.path.join(directory, "DesignerFixture.Controls.dll"),
             "package": "DesignerFixture.Controls", "isRoot": True},
            {"path": os.path.join(directory, "DesignerFixture.Dependency.dll"),
             "package": "DesignerFixture.Controls", "isRoot": False},
        ],
        "startupMethods": [],
        "diagnostics": [],
    }


def check_project_controls(connection, directory):
    connection.send(fixture_controls(directory, "net10.0-windows10.0.19041.0/win-x64"))
    error = connection.expect(of_type("designer.error"), "designer.error for a Windows manifest", 10)
    check("Mac Catalyst" in error["message"], "a Windows-targeted manifest is rejected with designer.error")

    connection.send(fixture_controls(directory, "net10.0-maccatalyst"))
    toolbox = connection.expect(
        lambda m: m.get("type") == "designer.toolboxChanged"
        and any(item["controlType"] == "DesignerFixture.Controls.FixtureControl" for item in m["toolboxItems"]),
        "toolbox with the fixture control")
    check(True, f"project control assembly loaded ({len(toolbox['toolboxItems'])} toolbox items)")
    connection.send({"type": "host.command", "command": "insertControl",
                     "controlType": "DesignerFixture.Controls.FixtureControl"})
    change = expect_document_change(connection, "inserting the project control changed the document",
                                    lambda text: "FixtureControl" in text)
    connection.send({"type": "document.applied", "revision": change["revision"]})
    connection.send({"type": "host.command", "command": "undo"})
    undone = expect_document_change(connection, "undo removed the project control",
                                    lambda text: "FixtureControl" not in text)
    connection.send({"type": "document.applied", "revision": undone["revision"]})


def check_source_navigation(connection, text):
    """selectAt and designer.revealSource (PROTOCOL.md section 6) against the host's text."""
    connection.drain(1.0)
    entry = text.find("<Entry")
    check(entry >= 0, "the page has an <Entry> to navigate to")
    connection.send({"type": "host.command", "command": "selectAt", "offset": entry + 3})
    selected = connection.expect(
        lambda m: m.get("type") == "designer.selectionChanged" and m["selection"].get("selectionCount") == 1,
        "selectAt to select an element")
    check(selected["selection"]["displayName"] == "Entry", "selectAt selected the element at the caret")
    after = connection.drain(1.5)
    check(not any(m.get("type") == "designer.revealSource" for m in after),
          "selectAt does not reveal the source back to the host")

    hierarchy = [m for m in after if m.get("type") == "designer.hierarchyChanged"][-1]["hierarchyItems"]
    target = next(item for item in hierarchy if item["displayName"] == "Label" and not item["isSelected"])
    connection.send({"type": "host.command", "command": "selectElement", "elementId": target["elementId"]})
    reveal = connection.expect(of_type("designer.revealSource"), "selectElement to reveal the source")
    start, end = reveal["sourceRange"]["start"], reveal["sourceRange"]["end"]
    check(text.startswith("<Label", start) and text[end - 1] == ">" and text.count("<", start, end) >= 1,
          f"revealSource points at a <Label> element ({start}..{end})")


def check_structure_commands(connection, text):
    """Grid row commands, wrapIn and unwrap on a <Border> in a Grid with RowDefinitions="Auto,*"."""
    connection.drain(1.0)
    border = text.find("<Border")
    check(border >= 0 and 'RowDefinitions="Auto,*"' in text, "the page has a <Border> in a two-row Grid")
    connection.send({"type": "host.command", "command": "selectAt", "offset": border + 3})
    selection = connection.expect(
        lambda m: m.get("type") == "designer.selectionChanged" and m["selection"].get("displayName") == "Border",
        "selectAt to select the Border")["selection"]
    check(selection.get("canEditGridRows") and selection.get("canDeleteGridRow"),
          "the snapshot allows inserting and deleting rows of the Border's Grid")
    check(selection.get("canEditGridColumns") and not selection.get("canDeleteGridColumn"),
          "the snapshot allows inserting columns but not deleting the only one")
    containers = [container["controlType"] for container in selection.get("wrapContainers") or []]
    check("Microsoft.Maui.Controls.VerticalStackLayout" in containers,
          f"the snapshot offers wrapContainers ({len(containers)})")
    check(selection.get("canUnwrap"), "the snapshot allows unwrapping the Border")

    connection.send({"type": "host.command", "command": "insertRowBelow"})
    inserted = expect_document_change(connection, "insertRowBelow added a row to the Grid",
                                      lambda xaml: 'RowDefinitions="Auto,*,*"' in xaml)
    connection.send({"type": "document.applied", "revision": inserted["revision"]})
    connection.send({"type": "host.command", "command": "undo"})
    undone = expect_document_change(connection, "undo removed the row again", lambda xaml: xaml == text)
    connection.send({"type": "document.applied", "revision": undone["revision"]})

    stacks = text.count("<VerticalStackLayout")
    connection.send({"type": "host.command", "command": "selectAt", "offset": border + 3})
    connection.send({"type": "host.command", "command": "wrapIn",
                     "controlType": "Microsoft.Maui.Controls.VerticalStackLayout"})
    # The new container's selection snapshot may arrive before or after the document change.
    selections = []

    def wrapped_change(message):
        if message.get("type") == "designer.selectionChanged":
            selections.append(message["selection"])
        return (message.get("type") == "document.changed"
                and message["xaml"].count("<VerticalStackLayout") == stacks + 1)

    wrapped = connection.expect(wrapped_change, "wrapIn to put the Border into a VerticalStackLayout")
    check(True, f"wrapIn put the Border into a VerticalStackLayout (revision {wrapped['revision']})")
    connection.send({"type": "document.applied", "revision": wrapped["revision"]})
    selections += [m["selection"] for m in connection.drain(1.0) if m.get("type") == "designer.selectionChanged"]
    wrapper = selections[-1] if selections else {}
    check(wrapper.get("selectionCount") == 1 and wrapper.get("displayName") != "Border" and wrapper.get("canUnwrap"),
          f"the new container ({wrapper.get('displayName')}) is selected and can be unwrapped")
    connection.send({"type": "host.command", "command": "unwrap"})
    # Elements that moved are written in the designer's own formatting, so compare the XML.
    unwrapped = expect_document_change(connection, "unwrap restored the original element tree",
                                       lambda xaml: same_xml(xaml, text))
    connection.send({"type": "document.applied", "revision": unwrapped["revision"]})


def check_property_defaults(connection, text):
    """Unset properties show their defaults; Reset (inspector) and setProperty without a value
    (host) remove the attribute, and only an edit writes anything."""
    connection.drain(1.0)
    grid = text.find("<Grid")
    check(grid >= 0 and ' Padding="24"' in text[grid:text.find(">", grid)] and "RowSpacing=" in text,
          "the page's first Grid sets Padding and RowSpacing")
    connection.send({"type": "host.command", "command": "selectAt", "offset": grid + 3})
    selection = connection.expect(
        lambda m: m.get("type") == "designer.selectionChanged" and m["selection"].get("displayName") == "Grid",
        "selectAt to select the Grid")["selection"]
    properties = {p["name"]: p for p in selection["properties"]}
    for name in ("IsVisible", "IsEnabled"):
        check(properties[name].get("isSet") is False and properties[name].get("defaultValue") == "True",
              f"the snapshot reports the unset {name} with its default True")
    check(properties["Padding"].get("isSet") is True and properties["Padding"].get("value") == "24",
          "the snapshot reports Padding as set")
    check(not any(m.get("type") == "document.changed" for m in connection.drain(2.0)),
          "selecting and showing the properties writes nothing")

    without_padding = text[:grid] + text[grid:].replace(' Padding="24"', "", 1)
    tree = devflow_tree()
    if tree is not None:
        for name in ("IsVisible", "IsEnabled"):
            switch = devflow_element(tree, f"property-{name}") or {}
            check(switch.get("value") == "True" and switch.get("opacity", 1) < 1,
                  f"the inspector shows the unset {name} on, dimmed")
        check((devflow_element(tree, "property-reset-Padding") or {}).get("isVisible") is True and
              (devflow_element(tree, "property-reset-IsVisible") or {}).get("isVisible") is False,
              "the inspector offers Reset for Padding only")
        devflow_tap("property-reset-Padding")
        reset = expect_document_change(connection, "the inspector's Reset removed Padding",
                                       lambda xaml: xaml == without_padding)
        connection.send({"type": "document.applied", "revision": reset["revision"]})
        connection.send({"type": "host.command", "command": "undo"})
        # A restored attribute is written after the element's other attributes.
        undone = expect_document_change(connection, "undo restored Padding", lambda xaml: same_xml(xaml, text))
        connection.send({"type": "document.applied", "revision": undone["revision"]})

    connection.send({"type": "host.command", "command": "setProperty",
                     "elementId": selection["elementId"], "propertyName": "RowSpacing"})
    reset = expect_document_change(connection, "setProperty without a value removed RowSpacing",
                                   lambda xaml: "RowSpacing=" not in xaml)
    connection.send({"type": "document.applied", "revision": reset["revision"]})
    connection.send({"type": "host.command", "command": "undo"})
    undone = expect_document_change(connection, "undo restored RowSpacing", lambda xaml: same_xml(xaml, text))
    connection.send({"type": "document.applied", "revision": undone["revision"]})
    # Give the following checks the original text, as if the user had reverted the file.
    connection.send({"type": "document.load", "xaml": text})
    connection.drain(2.0)


def devflow(path, body=None):
    request = urllib.request.Request(
        DEVFLOW_URL + path,
        data=None if body is None else json.dumps(body).encode("utf-8"),
        headers={"Content-Type": "application/json", "X-DevFlow-Lease": DEVFLOW_LEASE})
    with urllib.request.urlopen(request, timeout=30) as response:
        return json.load(response)


def devflow_tree():
    try:
        return devflow("/ui/tree")
    except (OSError, urllib.error.URLError, ValueError) as error:
        print(f"  info: DevFlow agent unavailable ({error}), skipping the inspector checks", flush=True)
        return None


def devflow_element(nodes, automation_id):
    for node in nodes:
        if node.get("automationId") == automation_id:
            return node
        found = devflow_element(node.get("children") or [], automation_id)
        if found:
            return found
    return None


def devflow_tap(automation_id):
    devflow("/agent/lease", {"action": "claim", "leaseId": DEVFLOW_LEASE, "holderKind": "agent", "label": "fake_host"})
    result = devflow("/ui/actions/tap", {"elementId": automation_id})
    check(result.get("success"), f"DevFlow tapped {automation_id} ({result.get('error') or 'ok'})")


def same_xml(first, second):
    """Whether two XML texts have the same elements, attributes and text, ignoring formatting."""
    def canonical(element):
        return (element.tag, sorted(element.attrib.items()), (element.text or "").strip(),
                [canonical(child) for child in element])
    return canonical(ElementTree.fromstring(first)) == canonical(ElementTree.fromstring(second))


def acknowledge_changes(connection, messages):
    """Acks every document.changed in messages, returning the newest one."""
    changes = [message for message in messages if message.get("type") == "document.changed"]
    if changes:
        newest = max(changes, key=lambda message: message["revision"])
        connection.send({"type": "document.applied", "revision": newest["revision"]})
        return newest
    return None


def expect_document_change(connection, description, predicate):
    change = connection.expect(
        lambda message: message.get("type") == "document.changed" and predicate(message["xaml"]),
        description)
    check(True, f"{description} (revision {change['revision']})")
    return change


def take_screenshot(path):
    """screencapture needs the Screen Recording permission; fall back to the DevFlow agent."""
    if subprocess.run(["screencapture", "-x", path], capture_output=True).returncode == 0:
        print(f"  screenshot (screencapture): {path}", flush=True)
        return
    try:
        with urllib.request.urlopen(DEVFLOW_SCREENSHOT_URL, timeout=10) as response, open(path, "wb") as out:
            out.write(response.read())
        print(f"  screenshot (DevFlow agent, screencapture failed): {path}", flush=True)
    except (OSError, urllib.error.URLError) as error:
        print(f"  screenshot failed: screencapture and DevFlow agent unavailable ({error})", flush=True)


def frontmost_pid():
    try:
        front = subprocess.run(["lsappinfo", "front"], capture_output=True, text=True, timeout=5).stdout.strip()
        info = subprocess.run(
            ["lsappinfo", "info", "-only", "pid", front], capture_output=True, text=True, timeout=5).stdout
    except (OSError, subprocess.SubprocessError):
        return None
    match = re.search(r"pid\s*=\s*(\d+)", info)
    return int(match.group(1)) if match else None


def run(args):
    xaml_path = os.path.abspath(args.xaml)
    with open(xaml_path, encoding="utf-8") as stream:
        xaml = stream.read()

    path = socket_path()
    server = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
    server.bind(path)
    server.listen(1)
    print(f"listening on {path}", flush=True)

    command = [args.designer, "--designer-socket", path, "--designer-file", xaml_path]
    manifest_path = None
    if args.startup_manifest:
        # Project controls known at launch, including a startup method (as the IDE does).
        manifest = fixture_controls(args.startup_manifest, "net10.0-maccatalyst")
        manifest["startupMethods"] = [{
            "package": "DesignerFixture.Controls", "assembly": "DesignerFixture.Controls",
            "type": "DesignerFixture.Controls.FixtureHostingExtensions", "method": "ConfigureFixture"}]
        del manifest["type"]
        manifest_path = path + ".manifest.json"
        with open(manifest_path, "w", encoding="utf-8") as stream:
            json.dump(manifest, stream)
        command += ["--designer-startup-manifest", manifest_path]
    if args.project_host:
        command.append("--designer-project-host")
    designer_log = open(args.designer_log, "w") if args.designer_log else subprocess.DEVNULL
    environment = dict(os.environ, MAUI_DESIGNER_DEVFLOW_PORT=str(DEVFLOW_PORT))
    process = subprocess.Popen(command, stdout=designer_log, stderr=subprocess.STDOUT, env=environment)
    print(f"launched designer pid {process.pid}", flush=True)
    connection = None
    try:
        connection = handshake(server, xaml, xaml_path, args.startup_timeout)
        settled = connection.drain(args.settle)
        hierarchies = [m for m in settled if m.get("type") == "designer.hierarchyChanged"]
        check(hierarchies and len(hierarchies[-1]["hierarchyItems"]) > 3,
              "designer.hierarchyChanged describes the loaded page")
        check(any(m.get("type") == "designer.toolboxChanged" and m["toolboxItems"] for m in settled),
              "designer.toolboxChanged lists toolbox items")
        acknowledge_changes(connection, settled)
        errors = [m["message"] for m in settled if m.get("type") == "designer.error"]
        check(not errors, f"no designer.error during startup {errors or ''}")
        if args.startup_manifest:
            check(any(m.get("type") == "designer.toolboxChanged" and any(
                item["controlType"] == "DesignerFixture.Controls.FixtureControl" for item in m["toolboxItems"])
                for m in settled), "startup manifest controls are in the toolbox")
        base_buttons = xaml.count("<Button")

        if args.screenshot:
            take_screenshot(args.screenshot)

        connection.send({"type": "host.command", "command": "insertControl",
                         "controlType": "Microsoft.Maui.Controls.Button"})
        inserted = expect_document_change(
            connection, "insertControl produced document.changed with a new Button",
            lambda text: text.count("<Button") == base_buttons + 1)
        revealed = connection.expect(of_type("designer.revealSource"), "the inserted control to be revealed", 3)
        start = revealed["sourceRange"]["start"]
        check(inserted["xaml"].startswith("<Button", start),
              "the inserted Button is revealed in the text sent just before")
        retried = connection.expect(
            lambda message: message.get("type") == "document.changed", "an unacknowledged change to be resent", 3)
        check(retried["revision"] == inserted["revision"], "unacknowledged change is resent with the same revision")
        connection.send({"type": "document.applied", "revision": inserted["revision"]})
        after_ack = [m for m in connection.drain(2.5) if m.get("type") == "document.changed"]
        check(not any(m["revision"] <= inserted["revision"] for m in after_ack),
              "no resend after document.applied")
        acknowledge_changes(connection, after_ack)

        if args.screenshot_after_insert:
            take_screenshot(args.screenshot_after_insert)

        connection.send({"type": "host.command", "command": "undo"})
        undone = expect_document_change(
            connection, "undo produced document.changed without the new Button",
            lambda text: text.count("<Button") == base_buttons)
        connection.send({"type": "document.applied", "revision": undone["revision"]})

        if "<Entry" in undone["xaml"]:
            check_source_navigation(connection, undone["xaml"])

        if "<Grid" in undone["xaml"]:
            check_property_defaults(connection, undone["xaml"])

        if "<Border" in undone["xaml"]:
            check_structure_commands(connection, undone["xaml"])

        if args.fixture_dir:
            check_project_controls(connection, args.fixture_dir)

        if args.reconnect:
            connection.close()
            connection = handshake(server, xaml, xaml_path, args.startup_timeout)
            check(True, "designer reconnected and repeated the handshake")
            replayed = connection.drain(args.settle)
            check(any(m.get("type") == "designer.toolboxChanged" for m in replayed),
                  "toolbox snapshot is replayed after reconnecting")
            acknowledge_changes(connection, replayed)

        if args.activate_other:
            # Put another app in front first so host.activate has something to do.
            subprocess.run(["open", "-a", args.activate_other], check=False)
            time.sleep(1.5)
        before = frontmost_pid()
        connection.send({"type": "host.activate"})
        time.sleep(1.5)
        after = frontmost_pid()
        print(f"  info: frontmost pid before host.activate: {before}, after: {after}, designer: {process.pid}",
              flush=True)
        if args.require_activation:
            check(after == process.pid, "host.activate brought the designer to the front")

        connection.send({"type": "host.close", "requestId": "close-1"})
        closed = connection.expect(of_type("designer.closed"), "designer.closed")
        check(closed.get("requestId") == "close-1", "designer.closed echoes the requestId")
        check("<ContentPage" in (closed.get("xaml") or ""), "designer.closed carries the final XAML")
        check(process.poll() is None, "designer process still running until the host kills it")
        print("PASS", flush=True)
        return 0
    except CheckFailed as failure:
        print(f"FAIL: {failure}", flush=True)
        return 1
    finally:
        if connection is not None:
            connection.close()
        server.close()
        if os.path.exists(path):
            os.unlink(path)
        if manifest_path and os.path.exists(manifest_path):
            os.unlink(manifest_path)
        if process.poll() is None:
            process.terminate()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
        if designer_log is not subprocess.DEVNULL:
            designer_log.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--designer", required=True, help="designer executable (inside the .app bundle)")
    parser.add_argument("--xaml", required=True, help="XAML page to load")
    parser.add_argument("--screenshot", help="screencapture file taken after the page loaded")
    parser.add_argument("--screenshot-after-insert", help="screencapture file taken after insertControl")
    parser.add_argument("--designer-log", help="file receiving the designer's stdout/stderr")
    parser.add_argument("--startup-timeout", type=float, default=60.0)
    parser.add_argument("--settle", type=float, default=4.0, help="seconds to wait after document.load")
    parser.add_argument("--no-reconnect", dest="reconnect", action="store_false",
                        help="skip dropping the connection to test reconnects")
    parser.add_argument("--fixture-dir",
                        help="folder with DesignerFixture.Controls.dll built for net10.0-maccatalyst; "
                             "tests manifests.push with project controls")
    parser.add_argument("--startup-manifest", metavar="FIXTURE_DIR",
                        help="pass the fixture controls in FIXTURE_DIR via --designer-startup-manifest")
    parser.add_argument("--project-host", action="store_true", help="also pass --designer-project-host")
    parser.add_argument("--activate-other", metavar="APP",
                        help="bring this app (e.g. Finder) to the front before sending host.activate")
    parser.add_argument("--require-activation", action="store_true",
                        help="fail when host.activate does not make the designer frontmost")
    sys.exit(run(parser.parse_args()))


if __name__ == "__main__":
    main()
