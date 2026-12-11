// SPDX-License-Identifier: GPL-3.0-only
// Counterpart of hosts/visualstudio/Editor/NativeDesignerHost.cs: reparents the designer's top-level window
// into a heavyweight AWT Canvas inside the editor tab (Windows only, via JNA).
package dev.mauidesigner.rider.embed

import com.intellij.openapi.Disposable
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.diagnostic.Logger
import com.intellij.util.concurrency.AppExecutorUtil
import com.sun.jna.Native
import com.sun.jna.Pointer
import com.sun.jna.platform.win32.Kernel32
import com.sun.jna.platform.win32.User32
import com.sun.jna.platform.win32.WinDef
import com.sun.jna.platform.win32.WinUser
import com.sun.jna.ptr.IntByReference
import java.awt.BorderLayout
import java.awt.Canvas
import java.awt.event.ComponentAdapter
import java.awt.event.ComponentEvent
import javax.swing.JComponent
import javax.swing.JPanel

/**
 * [onShortcut] receives a command name from [ShortcutMap] for keys pressed while the
 * embedded designer has the keyboard focus, unless [textInputFocused] says a designer text
 * box has it (`designer.focusChanged`): the text box gets those keys.
 */
class WindowsDesignerEmbedder(
    private val textInputFocused: () -> Boolean,
    private val onShortcut: (String) -> Unit,
) : Disposable {
    private val canvas = Canvas()
    val component: JComponent = JPanel(BorderLayout()).apply { add(canvas, BorderLayout.CENTER) }

    @Volatile
    private var designer: WinDef.HWND? = null
    private var originalStyle = 0L
    private var hook: KeyboardHook? = null
    @Volatile
    private var disposed = false

    init {
        canvas.addComponentListener(object : ComponentAdapter() {
            override fun componentResized(e: ComponentEvent) = resize()
            override fun componentShown(e: ComponentEvent) = resize()
        })
    }

    /** Waits (off the EDT) for the designer's main window, then embeds it on the EDT. */
    fun attach(pid: Long, onFailure: (String) -> Unit) {
        AppExecutorUtil.getAppExecutorService().execute {
            val window = waitForMainWindow(pid, MAIN_WINDOW_TIMEOUT_MILLIS)
            ApplicationManager.getApplication().invokeLater {
                if (disposed) return@invokeLater
                if (window == null) {
                    onFailure("The MAUI Designer did not create a window.")
                    return@invokeLater
                }
                try {
                    embed(window)
                } catch (e: Throwable) {
                    LOG.warn("MAUI Designer: could not embed the designer window", e)
                    onFailure("The designer window could not be embedded: ${e.message}")
                }
            }
        }
    }

    /** Process.MainWindowHandle: the first visible, unowned top-level window of [pid]. */
    private fun findMainWindow(pid: Long): WinDef.HWND? {
        var found: WinDef.HWND? = null
        User32.INSTANCE.EnumWindows({ hwnd, _ ->
            val owner = IntByReference()
            User32.INSTANCE.GetWindowThreadProcessId(hwnd, owner)
            if (owner.value.toLong() == pid &&
                User32.INSTANCE.IsWindowVisible(hwnd) &&
                User32.INSTANCE.GetWindow(hwnd, WinDef.DWORD(GW_OWNER.toLong())) == null
            ) {
                found = hwnd
                false
            } else {
                true
            }
        }, null)
        return found
    }

    private fun waitForMainWindow(pid: Long, timeoutMillis: Long): WinDef.HWND? {
        val deadline = System.currentTimeMillis() + timeoutMillis
        while (!disposed && System.currentTimeMillis() < deadline) {
            if (ProcessHandle.of(pid).map { !it.isAlive }.orElse(true)) return null
            findMainWindow(pid)?.let { return it }
            Thread.sleep(50)
        }
        return null
    }

    private fun hostWindow(): WinDef.HWND? {
        if (!canvas.isDisplayable) return null
        val pointer = Native.getComponentPointer(canvas) ?: return null
        return WinDef.HWND(pointer)
    }

    private fun embed(window: WinDef.HWND) {
        val host = hostWindow()
        if (host == null) {
            // The tab is not showing yet; retry once it is.
            AppExecutorUtil.getAppScheduledExecutorService().schedule(
                { ApplicationManager.getApplication().invokeLater { if (!disposed) embed(window) } },
                200, java.util.concurrent.TimeUnit.MILLISECONDS,
            )
            return
        }
        val style = User32.INSTANCE.GetWindowLongPtr(window, WinUser.GWL_STYLE).toLong()
        originalStyle = style
        val childStyle = (style and (WS_POPUP or WS_CAPTION or WS_THICKFRAME).inv()) or WS_CHILD
        User32.INSTANCE.SetWindowLongPtr(window, WinUser.GWL_STYLE, Pointer.createConstant(childStyle))
        if (User32.INSTANCE.SetParent(window, host) == null) {
            val error = Kernel32.INSTANCE.GetLastError()
            if (error != 0) throw IllegalStateException("SetParent failed with Win32 error $error")
        }
        designer = window
        resize()
        hook = KeyboardHook(window).also { it.start() }
    }

    private fun resize() {
        val window = designer ?: return
        val host = hostWindow() ?: return
        val bounds = WinDef.RECT()
        if (!User32.INSTANCE.GetClientRect(host, bounds)) return
        User32.INSTANCE.SetWindowPos(
            window, null, 0, 0,
            bounds.right - bounds.left, bounds.bottom - bounds.top,
            SWP_NOACTIVATE or SWP_FRAMECHANGED or SWP_SHOWWINDOW,
        )
    }

    /** Hands the window back to the desktop (`DestroyWindowCore` in the Visual Studio host). */
    fun detach() {
        hook?.stop()
        hook = null
        val window = designer ?: return
        designer = null
        try {
            User32.INSTANCE.SetWindowLongPtr(window, WinUser.GWL_STYLE, Pointer.createConstant(originalStyle))
            User32.INSTANCE.SetParent(window, null)
        } catch (e: Throwable) {
            LOG.warn("MAUI Designer: could not restore the designer window", e)
        }
    }

    override fun dispose() {
        disposed = true
        detach()
    }

    /**
     * The Visual Studio host intercepts accelerators in `TranslateAcceleratorCore`. Keys typed into the
     * reparented window go straight to the designer process, so a low-level keyboard hook
     * watches for the shortcut keys while the designer thread owns the focus.
     */
    private inner class KeyboardHook(private val window: WinDef.HWND) {
        @Volatile
        private var threadId = 0
        private var handle: WinUser.HHOOK? = null
        private val pressed = HashSet<Int>()
        private val procedure = WinUser.LowLevelKeyboardProc { code, wParam, info ->
            if (code >= 0 && handleKey(wParam.toInt(), info)) {
                WinDef.LRESULT(1)
            } else {
                User32.INSTANCE.CallNextHookEx(handle, code, wParam, WinDef.LPARAM(Pointer.nativeValue(info.pointer)))
            }
        }

        fun start() {
            Thread({
                threadId = Kernel32.INSTANCE.GetCurrentThreadId()
                handle = User32.INSTANCE.SetWindowsHookEx(
                    WinUser.WH_KEYBOARD_LL, procedure, Kernel32.INSTANCE.GetModuleHandle(null), 0,
                )
                val message = WinUser.MSG()
                while (User32.INSTANCE.GetMessage(message, null, 0, 0) > 0) {
                    User32.INSTANCE.TranslateMessage(message)
                    User32.INSTANCE.DispatchMessage(message)
                }
                handle?.let { User32.INSTANCE.UnhookWindowsHookEx(it) }
            }, "MAUI Designer keyboard hook").apply { isDaemon = true; start() }
        }

        fun stop() {
            if (threadId != 0) User32.INSTANCE.PostThreadMessage(threadId, WM_QUIT, WinDef.WPARAM(0), WinDef.LPARAM(0))
        }

        private fun handleKey(message: Int, info: WinUser.KBDLLHOOKSTRUCT): Boolean {
            val key = info.vkCode
            if (message == WM_KEYUP || message == WM_SYSKEYUP) {
                pressed.remove(key)
                return false
            }
            if (message != WM_KEYDOWN && message != WM_SYSKEYDOWN) return false
            if (!designerHasFocus()) return false
            val control = (User32.INSTANCE.GetAsyncKeyState(VK_CONTROL).toInt() and 0x8000) != 0
            val alt = (info.flags and LLKHF_ALTDOWN) != 0
            val shift = (User32.INSTANCE.GetAsyncKeyState(VK_SHIFT).toInt() and 0x8000) != 0
            val command = ShortcutMap.resolve(key, control, alt, shift) ?: return false
            // Swallowing the key would take Ctrl+Z, Ctrl+C and Delete from a designer text box.
            if (textInputFocused()) return false
            if (pressed.add(key)) onShortcut(command) // ignore auto-repeat
            return true
        }

        private fun designerHasFocus(): Boolean {
            val root = User32.INSTANCE.GetAncestor(window, GA_ROOT) ?: return false
            if (User32.INSTANCE.GetForegroundWindow() != root) return false
            val thread = User32.INSTANCE.GetWindowThreadProcessId(window, null)
            val info = WinUser.GUITHREADINFO()
            info.cbSize = info.size()
            return User32.INSTANCE.GetGUIThreadInfo(thread, info) && info.hwndFocus != null
        }
    }

    private companion object {
        val LOG = Logger.getInstance(WindowsDesignerEmbedder::class.java)
        const val MAIN_WINDOW_TIMEOUT_MILLIS = 20_000L
        const val GW_OWNER = 4
        const val GA_ROOT = 2
        const val WS_CHILD = 0x40000000L
        const val WS_POPUP = 0x80000000L
        const val WS_CAPTION = 0x00C00000L
        const val WS_THICKFRAME = 0x00040000L
        const val SWP_NOACTIVATE = 0x0010
        const val SWP_FRAMECHANGED = 0x0020
        const val SWP_SHOWWINDOW = 0x0040
        const val WM_QUIT = 0x0012
        const val WM_KEYDOWN = 0x0100
        const val WM_KEYUP = 0x0101
        const val WM_SYSKEYDOWN = 0x0104
        const val WM_SYSKEYUP = 0x0105
        const val VK_SHIFT = 0x10
        const val VK_CONTROL = 0x11
        const val LLKHF_ALTDOWN = 0x20
    }
}
