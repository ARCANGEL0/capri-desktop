import { App } from "astal/gtk3"
import GLib from "gi://GLib"
import { ChatWindow, toggleChat, openChat, closeChat } from "./chat.ts"

App.start({
    instanceName: "capri-chat",
    css: "window.capri-chat, .capri-chat-wrap, .capri-chat-wrap * { background-color: transparent; background-image: none; box-shadow: none; border: none; }",
    requestHandler(request: string, res: (r: string) => void) {
        const asked = request.trim()
        if (asked === "toggle") toggleChat()
        else if (asked === "open") openChat()
        else if (asked === "close") closeChat()
        else if (asked === "quit") { res("ok"); App.quit(); return }
        res("ok")
    },
    main() {
        ChatWindow()
        const capri = Number(GLib.getenv("CAPRI_PID") || 0)
        if (capri > 0) GLib.timeout_add_seconds(GLib.PRIORITY_DEFAULT, 2, () => {
            if (!GLib.file_test(`/proc/${capri}`, GLib.FileTest.EXISTS)) App.quit()
            return true
        })
        if (GLib.getenv("CAPRI_CHAT_OPEN") === "1") openChat()
        const ready = GLib.getenv("CAPRI_CHAT_READY")
        if (ready) GLib.file_set_contents(ready, String(GLib.getenv("CAPRI_PID") ?? ""))
        print("capri-chat ready")
    },
})
