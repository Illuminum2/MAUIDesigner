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
import platform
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
# Hosted designers start it only when MAUI_DESIGNER_DEVFLOW_PORT is set.
# FAKE_HOST_DEVFLOW_PORT picks another port, so several checks can run at once.
DEVFLOW_PORT = int(os.environ.get("FAKE_HOST_DEVFLOW_PORT", "9323"))
DEVFLOW_SCREENSHOT_URL = f"http://localhost:{DEVFLOW_PORT}/api/v1/ui/screenshot"
DEVFLOW_TREE_URL = f"http://localhost:{DEVFLOW_PORT}/api/v1/ui/tree"
DEVFLOW_TAP_URL = f"http://localhost:{DEVFLOW_PORT}/api/v1/ui/actions/tap"
DEVFLOW_FILL_URL = f"http://localhost:{DEVFLOW_PORT}/api/v1/ui/actions/fill"
DEVFLOW_ELEMENTS_URL = f"http://localhost:{DEVFLOW_PORT}/api/v1/ui/elements/"
DEVFLOW_LEASE_URL = f"http://localhost:{DEVFLOW_PORT}/api/v1/agent/lease"
DEVFLOW_WRITER = "fake_host"
# Optional host features (docs/PROTOCOL.md section 8); the --project checks answer and check them.
HOST_FEATURES = ["requestBuild", "revealSymbol", "diagnostics"]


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


def handshake(server, xaml, file_name, timeout, project=None):
    server.settimeout(timeout)
    try:
        sock, _ = server.accept()
    except socket.timeout:
        raise CheckFailed("the designer did not connect to the socket") from None
    sock.settimeout(None)
    connection = Connection(sock)
    connection.expect(of_type("designer.ready"), "designer.ready", timeout)
    connection.expect(of_type("manifests.request"), "manifests.request", timeout)
    connection.send({"type": "host.ready", "host": "fake-host", "fileName": file_name, "features": HOST_FEATURES})
    connection.send({"type": "document.load", "xaml": xaml, "fileName": file_name})
    if project:
        connection.send({"type": "project.info", "projectFile": project})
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


def check_canvas_text(fragment, description):
    """Checks through the DevFlow agent (Debug only) that an element's text contains fragment."""
    wait_for_tree(lambda tree: any(fragment in text for element in tree for text in texts(element)),
                  description, 15)
    check(True, description)


def native_fixture_controls(directory):
    """Startup manifest part for the DesignerFixture.Native test package, built for net10.0-maccatalyst."""
    directory = os.path.abspath(directory)
    rid = "maccatalyst-arm64" if platform.machine() == "arm64" else "maccatalyst-x64"
    return {
        "manifests": [{"package": "DesignerFixture.Native",
                       "xmlns": {"uri": "clr-namespace:DesignerFixture.Native;assembly=DesignerFixture.Native"}}],
        "assemblies": [{"path": os.path.join(directory, "DesignerFixture.Native.dll"),
                        "package": "DesignerFixture.Native", "isRoot": True}],
        "nativeLibraries": [{"path": os.path.join(directory, "runtimes", rid, "native", "libDesignerFixtureNative.dylib"),
                             "package": "DesignerFixture.Native"}],
        "startupMethods": [{"package": "DesignerFixture.Native", "assembly": "DesignerFixture.Native",
                            "type": "DesignerFixture.Native.NativeFixtureHostingExtensions",
                            "method": "ConfigureNativeFixture"}],
    }


def check_native_control(connection, project_host):
    """Inserts NativeFixtureControl; in a project host it calls into its native library."""
    connection.send({"type": "host.command", "command": "insertControl",
                     "controlType": "DesignerFixture.Native.NativeFixtureControl"})
    change = expect_document_change(connection, "inserting the native fixture control changed the document",
                                    lambda text: "NativeFixtureControl" in text)
    connection.send({"type": "document.applied", "revision": change["revision"]})
    if project_host:
        check_canvas_text("Native answer: 42", "the control shows the value from its native library")
    connection.send({"type": "host.command", "command": "undo"})
    undone = expect_document_change(connection, "undo removed the native fixture control",
                                    lambda text: "NativeFixtureControl" not in text)
    connection.send({"type": "document.applied", "revision": undone["revision"]})


def check_project_controls(connection, directory, project_host):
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
    if project_host:
        # FixtureControl is a bare View without a MAUI handler.
        check_canvas_text("no MAUI handler is registered for FixtureControl",
                          "the control without a handler is a design-time placeholder")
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
    target = next(item for item in hierarchy if item["displayName"] in ("Label", "Button") and not item["isSelected"])
    tag = "<" + target["displayName"]
    connection.send({"type": "host.command", "command": "selectElement", "elementId": target["elementId"]})
    reveal = connection.expect(of_type("designer.revealSource"), "selectElement to reveal the source")
    start, end = reveal["sourceRange"]["start"], reveal["sourceRange"]["end"]
    check(text.startswith(tag, start) and text[end - 1] == ">" and text.count("<", start, end) >= 1,
          f"revealSource points at a {tag}> element ({start}..{end})")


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
    hierarchies = [m for m in connection.drain(1.0) if m.get("type") == "designer.hierarchyChanged"]
    check(hierarchies, "a hierarchy snapshot follows the selection")
    row = next((item for item in hierarchies[-1]["hierarchyItems"] if item["isSelected"]), {})
    check(row.get("displayName") == "Border" and row.get("canWrap") and row.get("canUnwrap")
          and row.get("canEditGridRows") and row.get("canDeleteGridRow") and not row.get("canDeleteGridColumn"),
          "the Border's hierarchy row has the structure flags of its selection snapshot")
    check("Microsoft.Maui.Controls.VerticalStackLayout" in
          [container["controlType"] for container in hierarchies[-1].get("wrapContainers") or []],
          "the hierarchy snapshot lists the wrapContainers for a single element")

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

    # Unwrapping selected the Border again; its parent is the Grid.
    connection.send({"type": "host.command", "command": "selectParent"})
    connection.expect(
        lambda m: m.get("type") == "designer.selectionChanged" and m["selection"].get("displayName") == "Grid",
        "selectParent to select the Border's Grid")
    check(True, "selectParent selected the Border's Grid")


def devflow_tree():
    """The designer's MAUI visual tree from the Debug-only DevFlow agent."""
    with urllib.request.urlopen(DEVFLOW_TREE_URL, timeout=20) as response:
        return json.load(response)


def find_element(elements, automation_id):
    for element in elements or []:
        if element.get("automationId") == automation_id:
            return element
        found = find_element(element.get("children"), automation_id)
        if found:
            return found
    return None


def find_shown(elements, automation_id):
    """The element with the id that is shown: it and every ancestor visible. The inspector
    keeps the hidden rows of other property lists, and creates Reset buttons only when needed."""
    for element in elements or []:
        # DevFlow reports the Window itself as not visible.
        if element.get("isVisible") is False and element.get("type") != "Window":
            continue
        if element.get("automationId") == automation_id:
            return element
        found = find_shown(element.get("children"), automation_id)
        if found:
            return found
    return None


def texts(element):
    """The texts of the labels and buttons in an element, in tree order."""
    found = [element["text"]] if element.get("text") else []
    for child in element.get("children") or []:
        found += texts(child)
    return found


def wait_for_tree(predicate, description, timeout=DEFAULT_TIMEOUT):
    """Polls the visual tree until predicate(tree) returns something truthy."""
    deadline = time.monotonic() + timeout
    last_error = None
    while time.monotonic() < deadline:
        try:
            result = predicate(devflow_tree())
            if result:
                return result
        except (OSError, urllib.error.URLError, ValueError) as error:
            last_error = error
        time.sleep(0.5)
    raise CheckFailed(f"timed out waiting for {description}" + (f" ({last_error})" if last_error else ""))


def devflow_post(url, body, method="POST"):
    """Posts as the writer "fake_host"; the agent only lets the holder of its mutation lease act."""
    request = urllib.request.Request(
        url, data=json.dumps(body).encode("utf-8"), method=method,
        headers={"Content-Type": "application/json", "X-DevFlow-Writer": DEVFLOW_WRITER})
    with urllib.request.urlopen(request, timeout=10) as response:
        return json.loads(response.read() or b"{}")


def devflow_lease(action):
    """Claims (or renews, or releases) the agent's mutation lease; claiming never takes it from another session."""
    try:
        return devflow_post(DEVFLOW_LEASE_URL, {"action": action}).get("youHold", False)
    except urllib.error.HTTPError:
        return False


def devflow_tap(automation_id):
    """Taps an element. The agent refuses (409) while its last tree capture is stale, so this
    recaptures and retries; returns False when another DevFlow session holds the mutation lease."""
    return devflow_action(DEVFLOW_TAP_URL, {"elementId": automation_id})


def devflow_fill(automation_id, text):
    """Types text into an entry, like devflow_tap."""
    return devflow_action(DEVFLOW_FILL_URL, {"elementId": automation_id, "text": text})


def devflow_set_property(automation_id, name, value):
    """Sets a property of an element, like devflow_tap. The value goes as text: the agent drops the
    connection on a JSON number."""
    return devflow_action(f"{DEVFLOW_ELEMENTS_URL}{automation_id}/properties/{name}",
                          {"elementId": automation_id, "value": value}, method="PUT")


def devflow_action(url, body, method="POST"):
    automation_id = body["elementId"]
    for attempt in range(10):
        try:
            devflow_tree()
        except OSError:
            time.sleep(0.5)
            continue
        if not devflow_lease("claim"):
            return False
        try:
            devflow_post(url, body, method)
            return True
        except urllib.error.HTTPError as error:
            detail = error.read().decode("utf-8", "replace")
            if error.code == 409 and '"reason":"lease"' in detail:
                return False
            if error.code != 409 or attempt == 9:
                raise CheckFailed(f"{url.rsplit('/', 1)[-1]} on {automation_id} failed: {error.code} {detail[:300]}")
            time.sleep(0.5)
    raise CheckFailed(f"{url.rsplit('/', 1)[-1]} on {automation_id} failed: the DevFlow agent did not answer")


def bindings_texts(tree):
    section = find_element(tree, "inspector-bindings")
    return texts(section) if section else []


def check_bindings(connection, text, file_name, project=None):
    """Bindings against the project's build (docs/mvvm.md): the inspector resolves them,
    unbinding writes a text edit, and the template quick fix sets x:DataType. Needs a page
    with an <Entry Text="{Binding ...}"> and an item template with x:DataType, such as
    samples/SampleApp/Views/ProductsPage.xaml, and the Debug-only DevFlow agent. The edits
    are skipped when another DevFlow session holds the app's mutation lease."""
    connection.drain(1.0)
    entry = text.find("<Entry")
    binding = re.search(r'\n\s*Text="(\{Binding [^"]*\})"', text[entry:])
    template = re.search(r'<DataTemplate( x:DataType="[^"]+")>', text)
    check(entry >= 0 and binding and template, "the page has a bound <Entry> and a typed item template")
    connection.send({"type": "host.command", "command": "selectAt", "offset": entry + 3})
    connection.expect(
        lambda m: m.get("type") == "designer.selectionChanged" and m["selection"].get("displayName") == "Entry",
        "selectAt to select the Entry")
    shown = wait_for_tree(
        lambda tree: (lambda found: found if binding.group(1) in found and any("(observable)" in t for t in found)
                      else None)(bindings_texts(tree)),
        "the Bindings section to resolve the Entry's binding against the build", 60)
    check(True, f"the Bindings section resolves the Entry's Text binding ({' | '.join(shown[:8])})")
    tree = devflow_tree()
    check(not any(t in ("⚠", "ⓘ") for t in bindings_texts(tree)), "the Entry has no binding problems")
    problems = find_element(tree, "status-binding-problems")
    check(problems is not None and not problems.get("isVisible"), "the status bar reports no binding problems")

    try:
        check_reveal_symbol(connection, project)
        check_element_data_type(connection, text, entry)
        check_binding_edits(connection, text, file_name, entry, binding, template)
        check_template_edits(connection, text, file_name)
        check_build_request(connection, text, project)
    finally:
        devflow_lease("release")


def check_template_hierarchy(items):
    """Item templates are hierarchy rows under their items view, with their content below them."""
    by_id = {item["elementId"]: item for item in items}
    templates = [item for item in items if item["displayName"].endswith("(DataTemplate)")]
    check(templates and all(by_id.get(item.get("parentElementId"), {}).get("displayName") == "Collection View"
                            for item in templates if item["displayName"].startswith("ItemTemplate")),
          "the hierarchy lists the item template under its CollectionView")
    check(any(by_id.get(item.get("parentElementId"), {}).get("displayName", "").endswith("(DataTemplate)")
              for item in items),
          "the hierarchy lists the template's content under the template")


def check_template_edits(connection, text, file_name):
    """Selecting a Label inside the item template, seeing its binding against the template's
    x:DataType and editing it writes exactly that binding (docs/mvvm.md, open decision 6)."""
    label = re.search(r'<Label Text="\{Binding Name\}" />', text)
    check(label and text.rfind("<DataTemplate", 0, label.start()) > 0,
          "the page has a <Label Text=\"{Binding Name}\" /> in its item template")
    connection.send({"type": "host.command", "command": "selectAt", "offset": label.start() + 3})
    connection.expect(
        lambda m: m.get("type") == "designer.selectionChanged" and m["selection"].get("displayName") == "Label",
        "selectAt to select the Label in the item template")
    shown = wait_for_tree(
        lambda tree: (lambda found: found if "{Binding Name}" in found and any(t.startswith("Product") for t in found)
                      else None)(bindings_texts(tree)),
        "the Bindings section to resolve the template Label's binding against the template's x:DataType", 30)
    check(True, f"the template Label binds to its item type ({' | '.join(shown[:6])})")
    check(any("string · Name" in t for t in shown), "the binding resolves to Product.Name")
    if not (devflow_tap("bindings-edit-Text")):
        print("  skip: another DevFlow session holds the mutation lease, so the template binding is not edited")
        return
    wait_for_tree(lambda tree: find_element(tree, "binding-editor-path"), "the binding editor")
    check(devflow_fill("binding-editor-path", "Price") and devflow_tap("binding-editor-apply"),
          "the binding editor took the new path")
    expected = text[:label.start()] + '<Label Text="{Binding Price}" />' + text[label.end():]
    edited = expect_document_change(connection, "editing the template Label's binding changed only its path",
                                    lambda xaml: xaml == expected)
    connection.send({"type": "document.applied", "revision": edited["revision"]})
    connection.send({"type": "host.command", "command": "undo"})
    undone = expect_document_change(connection, "undo restored the template Label's binding",
                                    lambda xaml: xaml == text)
    connection.send({"type": "document.applied", "revision": undone["revision"]})
    check_template_canvas(connection, text, label)
    check_parent_command(connection, text, file_name, label)


def check_template_canvas(connection, text, label):
    """The canvas shows the item template as a sample item, and tapping the template Label there
    selects it."""
    connection.send({"type": "host.command", "command": "selectAt", "offset": label.start() + 3})
    selected = connection.expect(
        lambda m: m.get("type") == "designer.selectionChanged" and m["selection"].get("displayName") == "Label",
        "selectAt to select the Label in the item template")
    label_id = selected["selection"]["elementId"]
    chrome = f"chrome-{label_id}"
    wait_for_tree(lambda tree: (find_element(tree, chrome) or {}).get("isVisible"),
                  "the canvas to show the item template's Label as a sample item", 30)
    check(True, f"the canvas shows the item template's Label ({chrome})")
    collection = text.find("<CollectionView")
    connection.send({"type": "host.command", "command": "selectAt", "offset": collection + 3})
    connection.expect(
        lambda m: m.get("type") == "designer.selectionChanged" and m["selection"].get("elementId") != label_id,
        "selectAt to select the CollectionView")
    if not devflow_tap(chrome):
        print("  skip: another DevFlow session holds the mutation lease, so the sample Label is not tapped")
        return
    connection.expect(
        lambda m: m.get("type") == "designer.selectionChanged" and m["selection"].get("elementId") == label_id,
        "tapping the sample Label on the canvas to select it")
    check(True, "tapping the template's Label on the canvas selects it")


def check_parent_command(connection, text, file_name, label):
    """A Button in the item template is offered the page ViewModel's commands; choosing one
    writes the RelativeSource binding and passes the item as CommandParameter."""
    button = '<Button Text="{Binding Name}" />'
    templated = text[:label.start()] + button + text[label.end():]
    viewmodel = re.search(r'x:DataType="(\w+):(\w+ViewModel)"', text)
    check(viewmodel, "the page declares its ViewModel with x:DataType")
    connection.send({"type": "document.load", "xaml": templated, "fileName": file_name})
    connection.send({"type": "host.command", "command": "selectAt", "offset": label.start() + 3})
    connection.expect(
        lambda m: m.get("type") == "designer.selectionChanged" and m["selection"].get("displayName") == "Button",
        "selectAt to select the Button in the item template")
    wait_for_tree(lambda tree: "Product  (inherited)" in bindings_texts(tree) and find_element(tree, "bindings-command-Command"),
                  "the template Button's Command picker", 30)
    # The agent neither lists a Picker's items nor selects one by text. The picker offers "—", the
    # item's commands (a Product has none), then the ViewModel's by name: Add, Delete, Refresh.
    choice = f"DeleteCommand ({viewmodel.group(2)})"
    if not devflow_set_property("bindings-command-Command", "SelectedIndex", "2"):
        print("  skip: another DevFlow session holds the mutation lease, so the parent command is not chosen")
        connection.send({"type": "document.load", "xaml": text, "fileName": file_name})
        return
    expected = (text[:label.start()] + '<Button Text="{Binding Name}" Command="{Binding Source={RelativeSource '
                f'AncestorType={{x:Type {viewmodel.group(1)}:{viewmodel.group(2)}}}}}, Path=DeleteCommand}}" '
                'CommandParameter="{Binding .}" />' + text[label.end():])
    bound = expect_document_change(
        connection, "choosing the parent command wrote the RelativeSource binding and the item as parameter",
        lambda xaml: xaml == expected)
    connection.send({"type": "document.applied", "revision": bound["revision"]})
    wait_for_tree(
        lambda tree: (find_element(tree, "bindings-command-Command") or {}).get("value") == choice
        and any(f"{viewmodel.group(2)}, the page's ViewModel" in t for t in bindings_texts(tree)),
        "the Command row to show the parent ViewModel's command")
    check(True, f"the Command row shows {choice} as bound")
    check_command_parameter(connection, expected)
    connection.send({"type": "document.load", "xaml": text, "fileName": file_name})


def check_command_parameter(connection, text):
    """The CommandParameter row of a template Button bound with the item: "—" removes it and
    {Binding .} writes it back."""
    parameter = "bindings-parameter-CommandParameter"
    wait_for_tree(lambda tree: str((find_element(tree, parameter) or {}).get("value", "")).startswith("{Binding .}"),
                  "the CommandParameter row to show {Binding .}", 10)
    check(True, "the CommandParameter row shows the item, {Binding .}")
    if not devflow_set_property(parameter, "SelectedIndex", "0"):
        print("  skip: another DevFlow session holds the mutation lease, so CommandParameter is not changed")
        return
    button = text.find('<Button Text="{Binding Name}"')
    removed = text[:button] + text[button:].replace(' CommandParameter="{Binding .}"', "", 1)
    cleared = expect_document_change(connection, "choosing — removed CommandParameter", lambda xaml: xaml == removed)
    connection.send({"type": "document.applied", "revision": cleared["revision"]})
    wait_for_tree(lambda tree: (find_element(tree, parameter) or {}).get("value") == "—",
                  "the CommandParameter row to show —", 10)
    check(devflow_set_property(parameter, "SelectedIndex", "1"), "{Binding .} was chosen for CommandParameter")
    rebound = expect_document_change(connection, "choosing {Binding .} wrote CommandParameter back",
                                     lambda xaml: xaml == text)
    connection.send({"type": "document.applied", "revision": rebound["revision"]})


def check_binding_edits(connection, text, file_name, entry, binding, template):
    taps = devflow_tap("bindings-unbind-Text")
    if taps:
        unbound_text = text[:entry] + text[entry:].replace(binding.group(0), "", 1)
        unbound = expect_document_change(connection, "unbinding Text removed only its attribute",
                                         lambda xaml: xaml == unbound_text)
        connection.send({"type": "document.applied", "revision": unbound["revision"]})
        connection.send({"type": "host.command", "command": "undo"})
        # The writer appends a re-added attribute after the element's others, so compare the attributes.
        rebound = expect_document_change(
            connection, "undo restored the binding",
            lambda xaml: binding.group(1) in xaml and sorted(xaml.replace(" />", "\n").split("\n"))
            == sorted(text.replace(" />", "\n").split("\n")))
        connection.send({"type": "document.applied", "revision": rebound["revision"]})
    else:
        print("  skip: another DevFlow session holds the mutation lease, so the binding edits are not tapped")

    # Without the template's x:DataType the compiler binds the template to the ViewModel.
    untyped = text.replace(template.group(0), "<DataTemplate>", 1)
    connection.send({"type": "document.load", "xaml": untyped, "fileName": file_name})
    wait_for_tree(
        lambda tree: (find_element(tree, "status-binding-problems") or {}).get("isVisible"),
        "the status bar to report the template without x:DataType")
    check(True, "the status bar reports the template without x:DataType")
    diagnostics = connection.expect(
        lambda m: m.get("type") == "designer.diagnostics"
        and any(d["code"] == "TemplateWithoutDataType" for d in m["bindingDiagnostics"]),
        "designer.diagnostics with the template without x:DataType", 10)
    problem = next(d for d in diagnostics["bindingDiagnostics"] if d["code"] == "TemplateWithoutDataType")
    check(untyped.startswith("<DataTemplate", problem["sourceRange"]["start"]),
          f"designer.diagnostics points at the template ({problem['severity']}: {problem['message']})")
    connection.send({"type": "host.command", "command": "selectAt", "offset": untyped.find("<DataTemplate") + 3})
    connection.expect(
        lambda m: m.get("type") == "designer.selectionChanged"
        and m["selection"].get("displayName") == "ItemTemplate (DataTemplate)",
        "selectAt to select the item template")
    wait_for_tree(lambda tree: find_element(tree, "bindings-fix-TemplateWithoutDataType"),
                  "the quick fix for the template")
    check(True, "the item template offers the quick fix for its missing x:DataType")
    if taps and devflow_tap("bindings-fix-TemplateWithoutDataType"):
        fixed = expect_document_change(connection, "the quick fix wrote the template's x:DataType back into the text",
                                       lambda xaml: xaml == text)
        connection.send({"type": "document.applied", "revision": fixed["revision"]})
    else:
        connection.send({"type": "document.load", "xaml": text, "fileName": file_name})
    wait_for_tree(
        lambda tree: not (find_element(tree, "status-binding-problems") or {}).get("isVisible", True),
        "the binding problem to go away")
    check(True, "the binding problem is gone once the template has its x:DataType again")
    connection.expect(lambda m: m.get("type") == "designer.diagnostics" and not m["bindingDiagnostics"],
                      "designer.diagnostics without problems", 10)
    check(True, "designer.diagnostics clears the template's problem")


def check_reveal_symbol(connection, project):
    """Go to (designer.revealSymbol): the Entry's Text binding names the [ObservableProperty]
    field that generates its property, and the data context names the ViewModel type."""
    if not devflow_tap("bindings-reveal-Text"):
        print("  skip: another DevFlow session holds the mutation lease, so Go to is not tapped")
        return
    revealed = connection.expect(of_type("designer.revealSymbol"), "designer.revealSymbol for the Text binding", 10)
    symbol = revealed["symbol"]
    check(os.path.basename(revealed.get("projectFile") or "") == os.path.basename(project)
          and symbol["typeName"].endswith("ViewModel") and symbol.get("memberName")
          and symbol.get("sourceMemberName", "").lstrip("_").lower() == symbol["memberName"].lower()
          and symbol.get("sourceMemberKind") == "field",
          f"Go to on the Text binding names the field that generates it ({symbol})")
    check(devflow_tap("bindings-reveal-context"), "Go to on the data context was tapped")
    context = connection.expect(of_type("designer.revealSymbol"), "designer.revealSymbol for the data context", 10)
    check(context["symbol"]["typeName"] == symbol["typeName"] and not context["symbol"].get("memberName"),
          "Go to on the data context names the ViewModel type")


def check_element_data_type(connection, text, entry):
    """An element's own x:DataType: "Other type…" lists the build's other types, choosing one
    writes x:DataType on the element, and undo takes it out again."""
    wait_for_tree(lambda tree: find_element(tree, "bindings-element-data-type"), "the Entry's x:DataType picker")
    # The picker offers "None (inherit)", the ViewModels (the sample has one), then "Other type…".
    if not devflow_set_property("bindings-element-data-type", "SelectedIndex", "2"):
        print("  skip: another DevFlow session holds the mutation lease, so no x:DataType is chosen")
        return
    wait_for_tree(lambda tree: find_element(tree, "bindings-other-type-filter"), "the Other type list", 30)
    check(devflow_fill("bindings-other-type-filter", "Prod"), "the Other type list took a filter")
    wait_for_tree(lambda tree: find_element(tree, "bindings-other-type-Product"), "the Other type list to offer Product")
    check(devflow_tap("bindings-other-type-Product"), "Product was chosen in the Other type list")
    typed = expect_document_change(
        connection, "choosing Product wrote x:DataType on the Entry",
        lambda xaml: 'x:DataType="models:Product"' in xaml[entry:xaml.find("/>", entry)])
    connection.send({"type": "document.applied", "revision": typed["revision"]})
    connection.send({"type": "host.command", "command": "undo"})
    undone = expect_document_change(connection, "undo took the Entry's x:DataType out again", lambda xaml: xaml == text)
    connection.send({"type": "document.applied", "revision": undone["revision"]})


def check_build_request(connection, text, project):
    """Build to refresh: a C# source newer than the build shows the stale note with Build, which
    sends designer.requestBuild; a failed project.built shows its message."""
    directory = os.path.dirname(project)
    sources = [os.path.join(root, name) for root, folders, names in os.walk(directory)
               if not any(part in ("bin", "obj") for part in os.path.relpath(root, directory).split(os.sep))
               for name in names if name.endswith(".cs")]
    check(sources, "the project has C# sources")
    times = os.stat(sources[0])
    try:
        os.utime(sources[0])
        connection.send({"type": "host.command", "command": "selectAt", "offset": text.find("<Entry") + 3})
        wait_for_tree(lambda tree: find_element(tree, "bindings-build"), "the stale note's Build button", 30)
        check(True, "a C# source newer than the build shows Build next to the stale note")
        if not devflow_tap("bindings-build"):
            print("  skip: another DevFlow session holds the mutation lease, so Build is not tapped")
            return
        request = connection.expect(of_type("designer.requestBuild"), "designer.requestBuild", 10)
        check(os.path.basename(request.get("projectFile") or "") == os.path.basename(project),
              "Build sends designer.requestBuild for the project")
        failure = "fake_host does not build"
        connection.send({"type": "project.built", "projectFile": request["projectFile"], "succeeded": False,
                         "message": failure})
        wait_for_tree(lambda tree: failure in bindings_texts(tree), "the failed build's message", 10)
        check(True, "a failed project.built shows its message in the Bindings section")
    finally:
        os.utime(sources[0], ns=(times.st_atime_ns, times.st_mtime_ns))


def check_command_errors(connection):
    """A command that fails reaches the host as a designer.error that names it."""
    connection.send({"type": "host.command", "command": "selectElement", "elementId": "no-such-element"})
    error = connection.expect(of_type("designer.error"), "designer.error for selecting an unknown element")
    check(error.get("command") == "selectElement", "the designer.error names the failed command")


def first_grid_sets_padding_and_row_spacing(text):
    """Whether the page has what check_property_defaults needs (ComplexToolkitPage does)."""
    grid = text.find("<Grid")
    return grid >= 0 and ' Padding="24"' in text[grid:text.find(">", grid)] and "RowSpacing=" in text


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
    try:
        tree = devflow_tree()
    except (OSError, urllib.error.URLError, ValueError) as error:
        print(f"  info: DevFlow agent unavailable ({error}), skipping the inspector checks", flush=True)
        tree = None
    if tree is not None:
        for name in ("IsVisible", "IsEnabled"):
            switch = find_shown(tree, f"property-{name}") or {}
            check(switch.get("value") == "True" and switch.get("opacity", 1) < 1,
                  f"the inspector shows the unset {name} on, dimmed")
        check(find_shown(tree, "property-reset-Padding") is not None and
              find_shown(tree, "property-reset-IsVisible") is None,
              "the inspector offers Reset for Padding only")
    if tree is not None and not devflow_tap("property-reset-Padding"):
        print("  info: another DevFlow session holds the mutation lease, skipping the Reset tap", flush=True)
    elif tree is not None:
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


XAML_NAME = "{http://schemas.microsoft.com/winfx/2009/xaml}Name"
POINTER_ZOOMS = (0.5, 1, 2)
DEVFLOW_ACTIONS_URL = f"http://localhost:{DEVFLOW_PORT}/api/v1/invoke/actions"


def devflow(action, *args):
    """Runs a CanvasPointerProbe action of the Debug designer (docs/designer.md, "Pointer checks")."""
    try:
        if not devflow_lease("claim"):
            raise CheckFailed("another DevFlow session holds the mutation lease")
        result = devflow_post(f"{DEVFLOW_ACTIONS_URL}/{action}", {"args": list(args)})
    except urllib.error.HTTPError as error:
        raise CheckFailed(f"DevFlow action {action} failed: {error.code} {error.read()[:300]!r}") from None
    except (OSError, urllib.error.URLError) as error:
        raise CheckFailed(f"DevFlow action {action} failed: {error} (a Debug designer is needed)") from None
    if not result.get("success"):
        raise CheckFailed(f"DevFlow action {action} failed: {result}")
    return json.loads(result["returnValue"])


def element_by_name(xaml, name):
    root = ElementTree.fromstring(xaml)
    parents = {child: parent for parent in root.iter() for child in parent}
    element = next((e for e in root.iter() if e.get(XAML_NAME) == name), None)
    return element, parents.get(element)


def local_tag(element):
    return element.tag.rsplit("}", 1)[-1]


def centre(rect):
    return rect[0] + rect[2] / 2, rect[1] + rect[3] / 2


def design_to_window(state, x, y):
    canvas = state["canvas"]
    return canvas[0] + state["panX"] + x * state["zoom"], canvas[1] + state["panY"] + y * state["zoom"]


def select_with_handles(connection, name):
    """Selects an element over the protocol and waits until its handles are placed."""
    connection.send({"type": "host.command", "command": "selectElement", "elementId": name})
    deadline = time.monotonic() + 5
    while time.monotonic() < deadline:
        state = devflow("canvas-state")
        handles = state["elements"].get(name, {})
        if (handles.get("move") or {}).get("hitAtCentre") == "move-selection":
            return state
        time.sleep(0.2)
    raise CheckFailed(f"the selection handles of {name} cannot be hit: {devflow('canvas-state')['elements'].get(name)}")


def bounds_of(text, name):
    return element_by_name(text, name)[0].get("AbsoluteLayout.LayoutBounds")


def pointer_change(connection, description, predicate):
    change = expect_document_change(connection, description, predicate)
    connection.send({"type": "document.applied", "revision": change["revision"]})
    return change["xaml"]


def check_pointer_input(connection, xaml):
    """Drags, marquee, pan and zoom on samples/Pages/AbsoluteCanvasPage.xaml at several zooms."""
    for zoom in POINTER_ZOOMS:
        connection.send({"type": "document.load", "xaml": xaml})
        acknowledge_changes(connection, connection.drain(2.0))
        start = devflow("canvas-reset")
        focal = start["elements"]["MoveTarget"]["chrome"]
        state = devflow("canvas-pinch", zoom, focal[0], focal[1])
        anchored = state["elements"]["MoveTarget"]["chrome"]
        check(abs(state["zoom"] - zoom) < 1e-9 and abs(anchored[0] - focal[0]) < 0.01
              and abs(anchored[1] - focal[1]) < 0.01,
              f"{zoom:.0%}: pinching zooms about the pointer")
        prefix = f"{zoom:.0%}:"

        state = select_with_handles(connection, "MoveTarget")
        handles = state["elements"]["MoveTarget"]
        check(handles["resize"]["rect"][2:] == [12, 12] and handles["resize"]["hitAtCentre"] == "resize-selection-right-bottom",
              f"{prefix} the resize handle is 12 x 12 window points and can be hit")
        # The drags below keep clear of the alignment guides (5 screen points: 10 design
        # points at 50%), so that they snap to the grid, except where a check aims at a guide.
        x, y = centre(handles["move"]["rect"])
        devflow("canvas-drag", x, y, x + 42 * zoom, y + 59 * zoom, 8, "none")
        pointer_change(connection, f"{prefix} dragging the move handle by 42,59 moves and snaps the element",
                       lambda text: bounds_of(text, "MoveTarget") == "136,152,160,48")

        # 157 would snap to the grid at 160; its centre (237) aligns with the Stack's (236).
        state = select_with_handles(connection, "MoveTarget")
        x, y = centre(state["elements"]["MoveTarget"]["move"]["rect"])
        devflow("canvas-drag", x, y, x + 21 * zoom, y, 8, "none")
        pointer_change(connection, f"{prefix} an alignment guide beats the grid: centred on the Stack",
                       lambda text: bounds_of(text, "MoveTarget") == "156,152,160,48")

        state = select_with_handles(connection, "MoveTarget")
        x, y = centre(state["elements"]["MoveTarget"]["move"]["rect"])
        devflow("canvas-drag", x, y, x + 3 * zoom, y + 5 * zoom, 8, "command")
        pointer_change(connection, f"{prefix} Command+drag moves without snapping",
                       lambda text: bounds_of(text, "MoveTarget") == "159,157,160,48")

        state = select_with_handles(connection, "ResizeTarget")
        x, y = centre(state["elements"]["ResizeTarget"]["resize"]["rect"])
        devflow("canvas-drag", x, y, x + 49 * zoom, y + 33 * zoom, 8, "none")
        pointer_change(connection, f"{prefix} dragging the resize handle by 49,33 resizes and snaps the element",
                       lambda text: bounds_of(text, "ResizeTarget") == "320,96,168,72")

        state = devflow("canvas-state")
        first, second = state["elements"]["MoveTarget"]["chrome"], state["elements"]["ResizeTarget"]["chrome"]
        result = devflow("canvas-drag", first[0] - 10, second[1] - 10,
                         second[0] + second[2] + 10, first[1] + first[3] + 10, 8, "none")
        check(result["target"] == "canvas", f"{prefix} a drag on empty canvas reaches the canvas ({result})")
        selected = connection.expect(
            lambda m: m.get("type") == "designer.selectionChanged" and m["selection"].get("selectionCount") == 2,
            "the marquee to select two elements")
        check(selected, f"{prefix} the marquee selects the two elements it encloses")

        x, y = centre(second)
        devflow("canvas-drag", x, y, x + 41 * zoom, y - 31 * zoom, 8, "none")
        pointer_change(connection, f"{prefix} dragging an element's body moves it by the pointer's movement",
                       lambda text: bounds_of(text, "ResizeTarget") == "360,64,168,72")

        if zoom == 1:
            select_with_handles(connection, "TopEdge")
            check(True, f"{prefix} the move handle of an element at the top of the page (below it, clear of the ruler) can be hit")

        state = devflow("canvas-state")
        first = state["elements"]["MoveTarget"]["chrome"]
        canvas = state["canvas"]
        x, y = canvas[0] + 30, canvas[1] + canvas[3] - 60
        devflow("canvas-drag", x, y, x + 70, y - 40, 5, "option")
        panned = devflow("canvas-state")
        moved = panned["elements"]["MoveTarget"]["chrome"]
        check(abs(panned["panX"] - state["panX"] - 70) < 1e-6 and abs(panned["panY"] - state["panY"] + 40) < 1e-6
              and abs(moved[0] - first[0] - 70) < 0.01 and abs(moved[1] - first[1] + 40) < 0.01,
              f"{prefix} Option+drag pans the canvas with the pointer")

        state = select_with_handles(connection, "StackFirst")
        x, y = centre(state["elements"]["StackFirst"]["resize"]["rect"])
        devflow("canvas-drag", x, y, x + 41 * zoom, y + 1, 8, "none")

        def width_request_only(text):
            label = element_by_name(text, "StackFirst")[0]
            return (label.get("WidthRequest") == "320" and label.get("HeightRequest") is None
                    and label.get("AbsoluteLayout.LayoutBounds") is None)
        pointer_change(connection, f"{prefix} resizing a stack child sets only WidthRequest", width_request_only)

        state = devflow("canvas-state")
        source, target = state["elements"]["MoveTarget"]["chrome"], state["elements"]["Stack"]["chrome"]
        x, y = centre(source)
        devflow("canvas-drag", x, y, *centre(target), 8, "none")
        pointer_change(connection, f"{prefix} dragging an element into a stack reparents it",
                       lambda text: local_tag(element_by_name(text, "MoveTarget")[1]) == "VerticalStackLayout")

        # Selected, its handles are its own; it is grabbed between them.
        state = select_with_handles(connection, "StackSecond")
        label = state["elements"]["StackSecond"]["chrome"]
        x, y = label[0] + label[2] / 4, label[1] + label[3] / 2
        result = devflow("canvas-drag", x, y, *design_to_window(state, 700, 500), 8, "none")
        check(result["target"] == "chrome-StackSecond", f"{prefix} the stack's second label can be dragged ({result})")
        pointer_change(connection, f"{prefix} an element dragged out of a stack keeps the width it was rendered at",
                       lambda text: (bounds_of(text, "StackSecond") or "").split(",")[2:3] == ["280"])

        # Button is near the top of the Library, so it is in view without scrolling.
        item = devflow("view-rect", "toolbox-Microsoft.Maui.Controls.Button")
        check(item is not None and item["hitAtCentre"] == "toolbox-Microsoft.Maui.Controls.Button",
              f"{prefix} the Button toolbox item can be hit")
        buttons = xaml.count("<Button")
        x, y = centre(item["rect"])
        devflow("canvas-drag", x, y, *design_to_window(devflow("canvas-state"), 417, 177), 12, "none")
        pointer_change(connection, f"{prefix} dragging a toolbox item drops it at the pointer, snapped",
                       lambda text: text.count("<Button") == buttons + 1 and 'LayoutBounds="416,176,160,48"' in text)

    connection.send({"type": "document.load", "xaml": xaml})
    acknowledge_changes(connection, connection.drain(2.0))
    devflow("canvas-reset")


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
    manifest = None
    if args.startup_manifest:
        # Project controls known at launch, including a startup method (as the IDE does).
        manifest = fixture_controls(args.startup_manifest, "net10.0-maccatalyst")
        manifest["startupMethods"] = [{
            "package": "DesignerFixture.Controls", "assembly": "DesignerFixture.Controls",
            "type": "DesignerFixture.Controls.FixtureHostingExtensions", "method": "ConfigureFixture"}]
        del manifest["type"]
    if args.native_fixture_dir:
        # Its startup method calls the native library, so a failed lookup is a designer.error.
        manifest = manifest or {"target": "net10.0-maccatalyst", "manifests": [], "assemblies": [],
                                "startupMethods": [], "diagnostics": []}
        for key, values in native_fixture_controls(args.native_fixture_dir).items():
            manifest.setdefault(key, []).extend(values)
    if manifest:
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
        project = os.path.abspath(args.project) if args.project else None
        connection = handshake(server, xaml, xaml_path, args.startup_timeout, project)
        settled = connection.drain(args.settle)
        # A slow machine (CI) may still be rendering the page after --settle: wait for its
        # hierarchy, then settle again for whatever follows it.
        def loaded_hierarchy(message):
            return message.get("type") == "designer.hierarchyChanged" and len(message["hierarchyItems"]) > 3
        if not any(loaded_hierarchy(m) for m in settled):
            deadline = time.monotonic() + args.startup_timeout
            while time.monotonic() < deadline and not any(loaded_hierarchy(m) for m in settled):
                settled += connection.drain(1.0)
            settled += connection.drain(args.settle)
        hierarchies = [m for m in settled if m.get("type") == "designer.hierarchyChanged"]
        check(hierarchies and len(hierarchies[-1]["hierarchyItems"]) > 3,
              "designer.hierarchyChanged describes the loaded page")
        if "<CollectionView.ItemTemplate>" in xaml:
            check_template_hierarchy(hierarchies[-1]["hierarchyItems"])
        check(any(m.get("type") == "designer.toolboxChanged" and m["toolboxItems"] for m in settled),
              "designer.toolboxChanged lists toolbox items")
        acknowledge_changes(connection, settled)
        errors = [m["message"] for m in settled if m.get("type") == "designer.error"]
        check(not errors, f"no designer.error during startup {errors or ''}")
        if args.startup_manifest:
            check(any(m.get("type") == "designer.toolboxChanged" and any(
                item["controlType"] == "DesignerFixture.Controls.FixtureControl" for item in m["toolboxItems"])
                for m in settled), "startup manifest controls are in the toolbox")
        if args.native_fixture_dir:
            check(any(m.get("type") == "designer.toolboxChanged" and any(
                item["controlType"] == "DesignerFixture.Native.NativeFixtureControl" for item in m["toolboxItems"])
                for m in settled), "the native fixture control is in the toolbox")
        base_buttons = xaml.count("<Button")

        if args.screenshot:
            take_screenshot(args.screenshot)

        if args.pointer_checks:
            check_pointer_input(connection, xaml)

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

        if first_grid_sets_padding_and_row_spacing(undone["xaml"]):
            check_property_defaults(connection, undone["xaml"])

        if "<Border" in undone["xaml"]:
            check_structure_commands(connection, undone["xaml"])

        check_command_errors(connection)

        if args.project:
            check_bindings(connection, undone["xaml"], xaml_path, project)

        if args.fixture_dir:
            check_project_controls(connection, args.fixture_dir, args.project_host)

        if args.native_fixture_dir:
            check_native_control(connection, args.project_host)

        if args.reconnect:
            connection.close()
            connection = handshake(server, xaml, xaml_path, args.startup_timeout, project)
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
    parser.add_argument("--native-fixture-dir", metavar="DIR",
                        help="folder with DesignerFixture.Native.dll built for net10.0-maccatalyst; adds it to the "
                             "startup manifest and checks that its native library is resolved")
    parser.add_argument("--project-host", action="store_true", help="also pass --designer-project-host")
    parser.add_argument("--project", metavar="CSPROJ",
                        help="send project.info naming this project after document.load (its build is read for bindings)")
    parser.add_argument("--pointer-checks", action="store_true",
                        help="drag, marquee, pan and zoom through the Debug designer's DevFlow probe "
                             "(--xaml samples/Pages/AbsoluteCanvasPage.xaml)")
    parser.add_argument("--activate-other", metavar="APP",
                        help="bring this app (e.g. Finder) to the front before sending host.activate")
    parser.add_argument("--require-activation", action="store_true",
                        help="fail when host.activate does not make the designer frontmost")
    sys.exit(run(parser.parse_args()))


if __name__ == "__main__":
    main()
