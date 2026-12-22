import { App, Astal, Widget } from "astal/gtk3"
import { interval, timeout, execAsync } from "astal"
import Gdk from "gi://Gdk?version=3.0"
import GLib from "gi://GLib"
import { makePlane, trace, fillQuad, strokePath, tiltText, widthOf, fitSize, wordLines, RGB } from "./proj.ts"

const Cairo = (imports as any).cairo
const HERE = GLib.getenv("CAPRI_CHAT_DIR") || GLib.get_current_dir()
const CAPRI_DIR = `${GLib.get_user_config_dir()}/Capri`

const TITLE = "Quantico", MONO = "Tektur", ICONF = "Symbols Nerd Font", ROBOTO_BOLD = "Roboto Bold", RAJDHANI = "Rajdhani", PLAY = "Play"
const ENVELOPE = ""

const NEON: Record<string, RGB> = {
    notiftitle: [108, 230, 246], notiflbl: [108, 230, 246], overlay: [255, 42, 58], dock: [94, 244, 248], green: [80, 240, 150],
    amber: [255, 178, 36], notifred: [255, 74, 68], msggrey: [120, 130, 140], white: [225, 232, 242], notifbg: [0, 0, 0], dimred: [80, 15, 15],
}
const ALPHA: Record<string, number> = { notifbg: 1 }
const OVER: Record<string, boolean> = {}
try {
    const [ok, bytes] = GLib.file_get_contents(`${GLib.get_user_config_dir()}/cyberarch/user_colors.lua`)
    if (ok) for (const line of new TextDecoder().decode(bytes).split("\n")) {
        const o = /over\["(\w+)"\]\s*=\s*true/.exec(line)
        if (o) { OVER[o[1]] = true; continue }
        const m = /users\["(\w+)"\]\s*=\s*\{?\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*(?:,\s*([0-9.]+))?/.exec(line)
        if (!m || !NEON[m[1]]) continue
        NEON[m[1]] = [parseInt(m[2]), parseInt(m[3]), parseInt(m[4])]
        if (m[5] !== undefined) ALPHA[m[1]] = Math.max(0, Math.min(1, parseFloat(m[5])))
    }
} catch {}

const GREY = NEON.msggrey, RED = NEON.notifred
const PANEL_BG: RGB = [22, 30, 45]

const S = {
    messages: GLib.getenv("CAPRI_CHAT_MESSAGES") || "MESSAGES",
    title: GLib.getenv("CAPRI_CHAT_TITLE") || "CAPRI",
    hint: GLib.getenv("CAPRI_CHAT_HINT") || "Type a message...",
    close: GLib.getenv("CAPRI_CHAT_CLOSE") || "CLOSE",
    offline: GLib.getenv("CAPRI_CHAT_OFFLINE") || "// CAPRI ISN'T LISTENING",
}

const ICONW = 64, W = 400, HEADER = 48, ROWH = 50, ROW_GAP = 6, MAXROWS = 7, FOOTER_H = 24
const H = HEADER + MAXROWS * (ROWH + ROW_GAP) + FOOTER_H + 8
const TOTALW = ICONW + W
const FOOTER_Y = HEADER + MAXROWS * (ROWH + ROW_GAP) + 6
const INPUT_LINE = 18, INPUT_MOST = 4
let inputRows: string[] = [""]
const inputY = () => FOOTER_Y - 38 - (inputRows.length - 1) * INPUT_LINE
const inputH = () => 28 + (inputRows.length - 1) * INPUT_LINE
const visibleH = () => inputY() - 8 - HEADER
const MARGIN_L = 30, MARGIN_T = 170
const plane = makePlane({ w: TOTALW, h: H, yaw: -16, pitch: 5, roll: 1, focal: 1600, dist: 1600, pad: 26 })
const clamp = (n: number) => Math.max(0, Math.min(1, n))

type Line = { who: "her" | "you"; text: string; pending?: boolean; typing?: string; born: number }

let win: any = null, area: any = null, loop: any = null, poll: any = null, blink: any = null, icon: any = null
let visible = false, panelIntro = 0, animProg = 0, lastActivity = 0
let lines: Line[] = [], draft = "", scrollOffset = 0, stick = true, waiting = false

let glitchTimer = 0, glitchPhase = 0, headerDistort = 0
interface GlitchBlock { x: number; y: number; w: number; h: number; alpha: number; life: number; color: RGB }
interface HShiftBand { y: number; h: number; shift: number; alpha: number; life: number }
let glitchBlocks: GlitchBlock[] = [], hShiftBands: HShiftBand[] = []
const CORRUPT_COLORS: RGB[] = [[45, 35, 40], [55, 40, 45], [35, 50, 55], [65, 45, 35], [50, 38, 42], [40, 30, 50], [160, 30, 25], [120, 20, 18]]

const readJson = (path: string) => {
    try { const [ok, data] = GLib.file_get_contents(path); return ok ? JSON.parse(new TextDecoder().decode(data)) : null } catch { return null }
}

const link = () => {
    const j = readJson(`${CAPRI_DIR}/companion-listener.json`)
    if (!j || !j.port || !j.token) return null
    if (j.pid && !GLib.file_test(`/proc/${j.pid}`, GLib.FileTest.EXISTS)) return null
    return j
}

const post = async (body: any) => {
    const l = link()
    if (!l) throw new Error("offline")
    const out = await execAsync(["curl", "-s", "-m", "4", "-X", "POST", `http://127.0.0.1:${l.port}/event`,
        "-H", `X-Capri-Token: ${l.token}`, "-H", "Content-Type: application/json", "-d", JSON.stringify(body)])
    return JSON.parse(out)
}

const history = (): Line[] => {
    const j = readJson(`${CAPRI_DIR}/chat.json`)
    const list: any[] = Array.isArray(j?.messages) ? j.messages : []
    return list.filter((m) => m && typeof m.content === "string" && m.content.trim() && (m.role === "assistant" || m.role === "user" && !/^\(.*\)$/s.test(m.content.trim())))
        .map((m) => ({ who: m.role === "assistant" ? "her" : "you", text: m.content.trim().replace(/\s+/g, " "), born: 0 }))
}

const applyInput = () => {
    try {
        const gw = win?.get_window?.(); if (!gw) return
        const r = new Cairo.Region()
        const c = ([[0, 0], [TOTALW, 0], [TOTALW, H], [0, H]]).map(([u, v]) => plane.project(u, v))
        const xs = c.map(p => p[0]), ys = c.map(p => p[1])
        r.unionRectangle({ x: Math.floor(Math.min(...xs)) - 2, y: Math.floor(Math.min(...ys)) - 2, width: Math.ceil(Math.max(...xs) - Math.min(...xs)) + 4, height: Math.ceil(Math.max(...ys) - Math.min(...ys)) + 4 })
        gw.input_shape_combine_region(r, 0, 0)
    } catch {}
}

const keycap = (ctx: any, u: number, v: number, label: string, a: number) => {
    const s = 24, w = label.length > 1 ? Math.max(s, widthOf(ctx, label, TITLE, 13, true) + 12) : s
    const kp: [number, number][] = [[u, v], [u + w, v], [u + w, v + s], [u, v + s]]
    const L = NEON.notiflbl
    trace(ctx, plane, kp); ctx.setSourceRGBA(0.02, 0.06, 0.07, 0.55 * a); ctx.fill()
    ctx.setOperator(12); trace(ctx, plane, kp); ctx.setSourceRGBA(L[0] / 255, L[1] / 255, L[2] / 255, 0.25 * a); ctx.setLineWidth(4); ctx.stroke(); ctx.setOperator(2)
    trace(ctx, plane, kp); ctx.setSourceRGBA(L[0] / 255, L[1] / 255, L[2] / 255, 0.95 * a); ctx.setLineWidth(1); ctx.stroke()
    if (label) tiltText(ctx, plane, u + w / 2, v + s / 2 + 4, label, TITLE, 13, L, a, { bold: true, align: "c", glow: 0.6, extraRotate: 0.009 })
    return w
}

const layoutOf = (l: Line) => {
    const body = l.text || (l.typing !== undefined ? " " : "//")
    const idealW = 100 + Math.min(body.length * 4, 286)
    const fw = Math.min(W - 70, Math.max(117, idealW - 3))
    const cpl = Math.max(4, Math.floor((fw - 12) / 8))
    const rows = l.pending && !l.text ? [""] : wordLines(body, cpl)
    const fh = Math.max(36, 18 + rows.length * 22 + 10)
    return { fw, fh, rows }
}

const contentHeight = () => lines.reduce((sum, l) => sum + layoutOf(l).fh + ROW_GAP, 0)
const maxOffset = () => Math.max(0, contentHeight() - visibleH())
const clampScroll = () => { scrollOffset = Math.max(0, Math.min(maxOffset(), scrollOffset)); stick = scrollOffset >= maxOffset() - 1 }

const drawDataCorruption = (ctx: any, pa: number) => {
    if (pa < 0.3) return
    const tl = plane.project(ICONW, 0)
    const br = plane.project(ICONW + W, H)
    const ox = MARGIN_L, oy = MARGIN_T
    ctx.save()
    hShiftBands.forEach(band => {
        if (band.alpha < 0.01) return
        const a = band.alpha * pa
        const sy = tl[1] + (band.y / H) * (br[1] - tl[1]) + oy
        const sh = (band.h / H) * (br[1] - tl[1])
        const sx = band.shift * (br[0] - tl[0]) / W
        ctx.setSourceRGBA(60 / 255, 45 / 255, 50 / 255, a * 0.35)
        ctx.rectangle(tl[0] + ox + sx, sy, (br[0] - tl[0]), sh)
        ctx.fill()
        ctx.setSourceRGBA(150 / 255, 120 / 255, 110 / 255, a * 0.15)
        ctx.setLineWidth(0.5)
        ctx.moveTo(tl[0] + ox + sx, sy)
        ctx.lineTo(tl[0] + ox + sx + (br[0] - tl[0]), sy)
        ctx.stroke()
    })
    glitchBlocks.forEach(block => {
        if (block.alpha < 0.01) return
        const [r, g, b] = block.color
        const a = block.alpha * pa
        const p = plane.project(block.x, block.y)
        const pw = plane.project(block.x + block.w, block.y)
        const ph = plane.project(block.x, block.y + block.h)
        ctx.setSourceRGBA(r / 255, g / 255, b / 255, a * 0.55)
        ctx.rectangle(p[0] + ox, p[1] + oy, Math.max(1, Math.abs(pw[0] - p[0])), Math.max(1, Math.abs(ph[1] - p[1])))
        ctx.fill()
    })
    const minY = tl[1] + oy, maxY = br[1] + oy, minX = tl[0] + ox, maxX = br[0] + ox
    for (let sy = minY; sy < maxY; sy += 4) {
        const v = 0.008 + 0.005 * Math.sin(sy * 0.08 + glitchPhase * 0.02)
        ctx.setSourceRGBA(80 / 255, 30 / 255, 25 / 255, v * pa)
        ctx.setLineWidth(0.3)
        ctx.moveTo(minX, sy)
        ctx.lineTo(maxX, sy)
        ctx.stroke()
    }
    if (headerDistort > 0.01) {
        const offset = (Math.random() - 0.5) * 3 * headerDistort
        const hText = S.messages + " > " + S.title
        tiltText(ctx, plane, ICONW + 58 + offset * 2, 27, hText, TITLE, fitSize(ctx, hText, TITLE, 13, W - 90), [140, 80, 70], headerDistort * 0.3 * pa, { bold: true, glow: 0.2 })
    }
    ctx.restore()
}

const drawIcon = (ctx: any, pa: number) => {
    const iconA = clamp(animProg * 6) * pa
    try {
        if (!icon) icon = Cairo.ImageSurface.createFromPNG(`${HERE}/file_capri.png`)
        const [pw, ph] = [icon.getWidth(), icon.getHeight()]
        const iconDrawH = 90, iconDrawW = (pw / ph) * iconDrawH
        const iconX = 42 - iconDrawW / 2, iconY = -24
        ctx.save(); ctx.setSourceRGBA(1, 1, 1, iconA)
        const [sx, sy] = plane.project(iconX, iconY + iconDrawH / 2)
        const s = plane.scaleAt(iconX, iconY + iconDrawH / 2)
        ctx.translate(sx, sy); ctx.rotate(plane.angleAt(iconX, iconY + iconDrawH / 2)); ctx.scale(s, s)
        ctx.translate(0, -iconDrawH / 2)
        ctx.scale(iconDrawW / pw, iconDrawH / ph)
        ctx.setSourceSurface(icon, 0, 0); ctx.paintWithAlpha(iconA)
        ctx.restore()
    } catch {}
}

const bubbleShape = (x0: number, y0: number, x1: number, y1: number, mine: boolean): [number, number][] => {
    const bv = 7
    return mine
        ? [[x0, y0], [x1 - bv, y0], [x1, y0 + bv], [x1, y1 + 3], [x1 - 5, y1 + 3], [x1 - 10, y1], [x0 + bv, y1], [x0, y1 - bv]]
        : [[x0 + bv, y0], [x1, y0], [x1, y1 - bv], [x1 - bv, y1], [x0 + 10, y1], [x0 + 5, y1 + 3], [x0, y1 + 3], [x0, y0 + bv]]
}

const drawRows = (ctx: any, pa: number) => {
    const now = Date.now()
    if (stick) scrollOffset = maxOffset()
    ctx.save()
    trace(ctx, plane, [[ICONW + 12, HEADER - 2], [ICONW + W - 2, HEADER - 2], [ICONW + W - 2, inputY() - 6], [ICONW + 12, inputY() - 6]])
    ctx.clip()
    if (!link() && !waiting) tiltText(ctx, plane, ICONW + 22, HEADER + 26, S.offline, MONO, 11, GREY, 0.5 * pa)
    let acc = 0, shownRow = 0
    lines.forEach((l) => {
        const { fw, fh, rows } = layoutOf(l)
        const my = HEADER + acc - scrollOffset
        acc += fh + ROW_GAP
        if (my + fh < HEADER || my > inputY()) return
        const rowIntro = clamp((animProg - 0.25 - shownRow++ * 0.05) / 0.2) * (l.born ? clamp((now - l.born) / 60) : 1)
        const ma = clamp(rowIntro) * pa
        if (ma <= 0.01) return
        const mine = l.who === "you"
        const FC: RGB = mine ? NEON.green : NEON.dock
        const x0 = mine ? ICONW + W - 20 - fw : ICONW + 24
        const x1 = x0 + fw, y0 = my + 1, y1 = my + fh - 3
        const bp = bubbleShape(x0, y0, x1, y1, mine).map(([u, v]) => plane.project(u, v))
        const path = () => { ctx.newPath(); bp.forEach(([x, y], k) => k ? ctx.lineTo(x, y) : ctx.moveTo(x, y)); ctx.closePath() }
        ctx.setOperator(12); path(); ctx.setSourceRGBA(FC[0] / 255, FC[1] / 255, FC[2] / 255, 0.2 * ma); ctx.fill(); ctx.setOperator(2)
        path(); ctx.setSourceRGBA(FC[0] / 255, FC[1] / 255, FC[2] / 255, ma * 0.7); ctx.setLineWidth(0.8); ctx.stroke()
        if (l.pending && !l.text) {
            const phase = now / 220
            for (let i = 0; i < 3; i++) fillQuad(ctx, plane, x0 + 10 + i * 10, my + 21, x0 + 15 + i * 10, my + 26, FC, ma * (0.25 + 0.75 * clamp(Math.sin(phase - i * 0.9) * 0.5 + 0.5)))
            return
        }
        let ty = my + 24
        for (const line of rows) {
            tiltText(ctx, plane, x0 + 6, ty, line, PLAY, fitSize(ctx, line, PLAY, 14, fw - 14), FC, 0.85 * ma)
            ty += 22
        }
    })
    ctx.restore()
    const contentH = contentHeight()
    const seen = visibleH()
    if (contentH > seen) {
        const sbX = ICONW + W - 6, sbTop = HEADER + 4, sbH = seen - 8
        const thumbH = Math.max(8, sbH * (seen / contentH))
        const thumbTop = sbTop + (scrollOffset / (contentH - seen)) * (sbH - thumbH)
        fillQuad(ctx, plane, sbX, sbTop, sbX + 2, sbTop + sbH, NEON.dimred, 0.3 * pa)
        fillQuad(ctx, plane, sbX, thumbTop, sbX + 2, thumbTop + thumbH, NEON.overlay, 0.9 * pa)
    }
}

const INPUT_X0 = ICONW + 120, INPUT_X1 = ICONW + W - 46, INPUT_ROOM = INPUT_X1 - INPUT_X0 - 24

const wrapDraft = (ctx: any, text: string): string[] => {
    if (!text) return [""]
    const rows: string[] = []
    let line = ""
    for (const word of text.split(" ")) {
        const next = line ? line + " " + word : word
        if (widthOf(ctx, next, PLAY, 14) <= INPUT_ROOM) { line = next; continue }
        if (line) rows.push(line)
        line = word
        while (line.length > 1 && widthOf(ctx, line, PLAY, 14) > INPUT_ROOM) {
            let cut = line.length - 1
            while (cut > 1 && widthOf(ctx, line.slice(0, cut), PLAY, 14) > INPUT_ROOM) cut--
            rows.push(line.slice(0, cut))
            line = line.slice(cut)
        }
    }
    rows.push(line)
    return rows
}

const layoutInput = (ctx: any) => {
    const rows = wrapDraft(ctx, draft)
    const before = inputRows.length
    inputRows = rows.length > INPUT_MOST ? rows.slice(rows.length - INPUT_MOST) : rows
    if (inputRows.length !== before && stick) scrollOffset = maxOffset()
}

const drawInput = (ctx: any, fA: number) => {
    const x0 = INPUT_X0, x1 = INPUT_X1, y0 = inputY(), y1 = y0 + inputH(), bv = 8
    const A = NEON.amber
    const pts: [number, number][] = [[x0, y0], [x1 - bv, y0], [x1, y0 + bv], [x1, y1], [x0 + bv, y1], [x0, y1 - bv]]
    for (const [width, alpha] of [[9, 0.05], [5, 0.1], [2.5, 0.22]]) {
        trace(ctx, plane, pts); ctx.setSourceRGBA(A[0] / 255, A[1] / 255, A[2] / 255, alpha * fA); ctx.setLineWidth(width); ctx.stroke()
    }
    trace(ctx, plane, pts); ctx.setSourceRGBA(A[0] / 255, A[1] / 255, A[2] / 255, 0.14 * fA); ctx.fill()
    trace(ctx, plane, pts); ctx.setSourceRGBA(A[0] / 255, A[1] / 255, A[2] / 255, 0.95 * fA); ctx.setLineWidth(1.1); ctx.stroke()
    if (!draft) tiltText(ctx, plane, x0 + 10, y0 + 19, S.hint, PLAY, fitSize(ctx, S.hint, PLAY, 13, INPUT_ROOM), GREY, 0.7 * fA)
    else inputRows.forEach((row, i) => tiltText(ctx, plane, x0 + 10, y0 + 19 + i * INPUT_LINE, row, PLAY, 14, A, 0.98 * fA, { glow: 0.5, bloom: 0.35 }))
    if (Math.floor(Date.now() / 500) % 2 === 0) {
        const last = inputRows[inputRows.length - 1] ?? ""
        const cx = x0 + 10 + (draft ? widthOf(ctx, last, PLAY, 14) : 0) + 2
        const cy = y0 + (inputRows.length - 1) * INPUT_LINE
        fillQuad(ctx, plane, cx - 1, cy + 5, cx + 3, y1 - 5, A, 0.25 * fA)
        fillQuad(ctx, plane, cx, cy + 7, cx + 2, y1 - 7, A, 0.95 * fA)
    }
    const kx = ICONW + W - 38, ky = y1 - 26, L = NEON.notiflbl
    keycap(ctx, kx, ky, "", fA)
    strokePath(ctx, plane, [[kx + 17, ky + 6], [kx + 17, ky + 13], [kx + 7, ky + 13]], L, 0.95 * fA, 1.4)
    strokePath(ctx, plane, [[kx + 10, ky + 10], [kx + 7, ky + 13], [kx + 10, ky + 16]], L, 0.95 * fA, 1.4)
}

const draw = (ctx: any) => {
    if (panelIntro <= 0) return
    const pa = clamp(panelIntro / 0.25)
    if (animProg > 0) drawIcon(ctx, pa)
    if (animProg > 0) {
        const GL = ICONW + 10, GR = ICONW + W - 4, GT = HEADER - 19, GB = FOOTER_Y + 2
        fillQuad(ctx, plane, GL, GT, GR, GB, OVER.notifbg ? NEON.notifbg : PANEL_BG, 0.25 * pa * (ALPHA.notifbg ?? 1))
        fillQuad(ctx, plane, GL, GT, GR, GB, NEON.notiftitle, 0.02 * pa * (ALPHA.notifbg ?? 1))
        strokePath(ctx, plane, [[GL, GT], [GL, GB]], [60, 100, 130], 0.1 * pa, 0.8)
        strokePath(ctx, plane, [[GL, GB], [GR, GB]], [60, 100, 130], 0.1 * pa, 0.8)
        strokePath(ctx, plane, [[GR, GT], [GR, GB]], [60, 100, 130], 0.1 * pa, 0.8)
    }
    if (animProg > 0.10) {
        const labelA = clamp((animProg - 0.10) * 5) * pa
        const BCYAN = NEON.notiftitle
        tiltText(ctx, plane, ICONW + 22, 16, ENVELOPE, ICONF, 13, BCYAN, labelA * 0.9, { bold: true, glow: 0.6 })
        const messagesSize = fitSize(ctx, S.messages, RAJDHANI, 18, 94)
        tiltText(ctx, plane, ICONW + 42, 16, S.messages, RAJDHANI, messagesSize, BCYAN, labelA, { bold: true, glow: 0.6 })
        const messagesEnd = ICONW + 42 + widthOf(ctx, S.messages, RAJDHANI, messagesSize)
        tiltText(ctx, plane, messagesEnd + 8, 16, ">", ROBOTO_BOLD, 11, BCYAN, labelA, { glow: 0.6 })
        const appSize = fitSize(ctx, S.title, RAJDHANI, 23, ICONW + W - messagesEnd - 40)
        tiltText(ctx, plane, messagesEnd + 20, 17, S.title, RAJDHANI, appSize, BCYAN, labelA, { bold: true, glow: 0.6 })
        const barY = 26, msgBarEnd = messagesEnd + 3
        const titleBarEnd = Math.min(ICONW + W - 20, messagesEnd + 20 + widthOf(ctx, S.title, RAJDHANI, appSize) + 4)
        fillQuad(ctx, plane, ICONW + 12, barY, msgBarEnd, barY + 2, BCYAN, 0.75 * labelA)
        fillQuad(ctx, plane, msgBarEnd + 14, barY, titleBarEnd, barY + 2, BCYAN, 0.75 * labelA)
        strokePath(ctx, plane, [[titleBarEnd + 4, barY + 0.5], [ICONW + W - 8, barY + 0.5]], NEON.overlay, 0.4 * labelA, 1.2)
    }
    drawDataCorruption(ctx, pa)
    layoutInput(ctx)
    drawRows(ctx, pa)
    const fA = clamp((animProg - 0.30) * 5) * pa
    if (fA > 0.01) {
        drawInput(ctx, fA)
        strokePath(ctx, plane, [[ICONW + 12, FOOTER_Y], [ICONW + W - 2, FOOTER_Y]], NEON.overlay, 0.6 * fA, 1.5)
        const closeSize = fitSize(ctx, S.close, ROBOTO_BOLD, 10, 44)
        const capW = Math.max(24, widthOf(ctx, "ESC", TITLE, 13, true) + 12)
        keycap(ctx, ICONW + W - 14 - widthOf(ctx, S.close, ROBOTO_BOLD, closeSize) - 6 - capW, FOOTER_Y + 7, "ESC", fA)
        tiltText(ctx, plane, ICONW + W - 14, FOOTER_Y + 22, S.close, ROBOTO_BOLD, closeSize, RED, fA, { bold: true, align: "r", glow: 0.7, bloom: 0.3 })
    }
}

const kick = () => {
    lastActivity = Date.now()
    if (loop) return
    loop = interval(16, () => {
        const sm = GLib.getenv("CAPRI_CHAT_STILL") !== "1"
        if (visible && panelIntro < 1) panelIntro = sm ? Math.min(1, panelIntro + 0.04) : 1
        if (!visible && panelIntro > 0) panelIntro = sm ? Math.max(0, panelIntro - 0.06) : 0
        if (visible && animProg < 1) animProg = sm ? Math.min(1, animProg + 0.02) : 1
        if (!visible) animProg = sm ? Math.max(0, animProg - 0.06) : 0
        for (const l of lines) if (l.typing !== undefined) {
            const step = l.typing.length - l.text.length > 120 ? 3 : 1
            l.text = l.typing.slice(0, l.text.length + step)
            if (l.text.length >= l.typing.length) { l.text = l.typing; delete l.typing }
        }
        glitchTimer++
        glitchPhase += 0.3
        if (sm && glitchTimer > 120 + Math.random() * 300 && lines.length > 0) {
            glitchTimer = 0
            const r = Math.random()
            if (r < 0.35) {
                hShiftBands.push({ y: Math.floor(Math.random() * (H - 4)) + 2, h: 1 + Math.floor(Math.random() * 3), shift: (Math.random() > 0.5 ? 1 : -1) * (2 + Math.floor(Math.random() * 6)), alpha: 0.15 + Math.random() * 0.25, life: 3 + Math.floor(Math.random() * 6) })
            } else if (r < 0.65) {
                const count = 2 + Math.floor(Math.random() * 4)
                const baseY = Math.floor(Math.random() * (H - 20)) + 10
                const baseX = ICONW + 8 + Math.floor(Math.random() * W * 0.3)
                for (let i = 0; i < count; i++) glitchBlocks.push({ x: baseX + Math.floor(Math.random() * W * 0.5), y: baseY + Math.floor(Math.random() * 20) - 10, w: 1 + Math.floor(Math.random() * 5), h: 1 + Math.floor(Math.random() * 3), alpha: 0.12 + Math.random() * 0.2, life: 3 + Math.floor(Math.random() * 7), color: CORRUPT_COLORS[Math.floor(Math.random() * CORRUPT_COLORS.length)] })
            } else if (r < 0.8) {
                glitchBlocks.push({ x: ICONW + 10 + Math.floor(Math.random() * (W - 40)), y: Math.floor(Math.random() * (H - 10)) + 5, w: 4 + Math.floor(Math.random() * 12), h: 1 + Math.floor(Math.random() * 2), alpha: 0.08 + Math.random() * 0.15, life: 4 + Math.floor(Math.random() * 8), color: CORRUPT_COLORS[Math.floor(Math.random() * CORRUPT_COLORS.length)] })
            } else if (r < 0.92) headerDistort = 0.15 + Math.random() * 0.3
        }
        hShiftBands = hShiftBands.filter(b => { b.life--; b.alpha *= 0.7; return b.life > 0 && b.alpha > 0.005 })
        glitchBlocks = glitchBlocks.filter(b => { b.life--; b.alpha *= 0.72; return b.life > 0 && b.alpha > 0.005 })
        if (headerDistort > 0) headerDistort *= 0.68
        area?.queue_draw()
        const animating = (visible && panelIntro < 1) || (!visible && panelIntro > 0) || animProg > 0.01 && !visible || (visible && animProg < 1)
            || hShiftBands.length > 0 || glitchBlocks.length > 0 || waiting || lines.some(l => l.typing !== undefined || l.born && Date.now() - l.born < 400)
        if (!animating && Date.now() - lastActivity > 400) { loop.cancel(); loop = null }
        if (!visible && panelIntro <= 0 && win) win.visible = false
    })
}

const finish = () => {
    poll?.cancel(); poll = null
    waiting = false
    const last = lines[lines.length - 1]
    if (last?.pending) { if (!last.text && last.typing === undefined) lines.pop(); else last.pending = false }
    kick()
}

const send = async () => {
    const text = draft.trim()
    if (!text || waiting) return
    draft = ""; stick = true; waiting = true
    lines.push({ who: "you", text, born: Date.now() }, { who: "her", text: "", pending: true, born: Date.now() })
    kick()
    const answer = (r: any) => String(r?.full ?? (r?.done ? r?.text : "") ?? "")
    let before = "", liveSeen = 0
    try { const r0 = await post({ kind: "reply" }); before = answer(r0); liveSeen = Number(r0?.liveSeq ?? 0) } catch {}
    try {
        const ok = await post({ kind: "hear", text, chat: true })
        if (!ok?.ok) throw new Error("refused")
    } catch { finish(); return }
    let seen = false, quietSince = 0, misses = 0
    const started = Date.now()
    poll = interval(250, () => {
        post({ kind: "reply" }).then((r) => {
            const said = answer(r)
            if (r?.thinking) { seen = true; quietSince = 0 }
            const seq = Number(r?.liveSeq ?? 0), live: string[] = Array.isArray(r?.live) ? r.live : []
            if (seq > liveSeen) {
                const fresh = live.slice(Math.max(0, live.length - (seq - liveSeen)))
                liveSeen = seq
                const at = lines.length && lines[lines.length - 1].pending ? lines.length - 1 : lines.length
                lines.splice(at, 0, ...fresh.filter((t) => typeof t === "string" && t.trim()).map((t) => ({ who: "her" as const, text: "", typing: t.trim().replace(/\s+/g, " "), born: Date.now() })))
                stick = true
            }
            if (r?.stale) { misses = 0; kick(); return }
            if (said && (seen || said !== before)) {
                const last = lines[lines.length - 1]
                if (last?.pending) { last.typing = said.replace(/\s+/g, " "); last.text = "" }
                finish()
            } else if (seen && !r?.thinking && !said) {
                if (!quietSince) quietSince = Date.now()
                else if (Date.now() - quietSince > 2000) finish()
            } else if (!r?.thinking && Date.now() - started > 120000 || Date.now() - started > 1200000) finish()
            kick()
            misses = 0
        }).catch(() => { if (++misses > 120) finish() })
    })
}

export const openChat = () => { if (!visible) toggleChat() }
export const closeChat = () => { if (visible) toggleChat() }

export const toggleChat = () => {
    visible = !visible
    blink?.cancel(); blink = null
    if (visible) {
        if (!waiting) lines = history().slice(-80)
        stick = true; panelIntro = 0; animProg = 0
        win.visible = true; win.present?.(); applyInput()
        blink = interval(500, () => { if (!loop) area?.queue_draw() })
    }
    kick()
}

const onKey = (e: any) => {
    let k = 0; try { const r = e.get_keyval?.(); k = r ? r[1] : e.keyval } catch { k = e.keyval }
    let state = 0; try { const s = e.get_state?.(); state = Array.isArray(s) ? s[1] : s } catch {}
    const ctrl = (state & Gdk.ModifierType.CONTROL_MASK) !== 0
    if (k === Gdk.KEY_Escape) { toggleChat(); return true }
    if (k === Gdk.KEY_Return || k === Gdk.KEY_KP_Enter) { send(); return true }
    if (k === Gdk.KEY_BackSpace) { draft = ctrl ? draft.replace(/\S*\s*$/, "") : [...draft].slice(0, -1).join(""); kick(); return true }
    if (k === Gdk.KEY_Page_Up || k === Gdk.KEY_Up) { scrollOffset -= k === Gdk.KEY_Up ? 40 : visibleH() * 0.8; clampScroll(); kick(); return true }
    if (k === Gdk.KEY_Page_Down || k === Gdk.KEY_Down) { scrollOffset += k === Gdk.KEY_Down ? 40 : visibleH() * 0.8; clampScroll(); kick(); return true }
    if (ctrl && (k === Gdk.KEY_v || k === Gdk.KEY_V)) {
        execAsync(["wl-paste", "-n"]).catch(() => execAsync(["xclip", "-o", "-selection", "clipboard"])).then((s) => { draft = (draft + String(s ?? "").replace(/\s+/g, " ")).slice(0, 2000); kick() }).catch(() => {})
        return true
    }
    if (ctrl) return false
    const uni = Gdk.keyval_to_unicode(k)
    if (uni >= 32) { draft = (draft + String.fromCodePoint(uni)).slice(0, 2000); kick(); return true }
    return false
}

export const ChatWindow = () => {
    area = new Widget.DrawingArea({})
    area.set_size_request(Math.round(plane.width), Math.round(plane.height))
    area.connect("draw", (_w: any, ctx: any) => { draw(ctx); return false })
    try { area.add_events(Gdk.EventMask.SCROLL_MASK | Gdk.EventMask.SMOOTH_SCROLL_MASK) } catch {}
    area.connect("scroll-event", (_w: any, e: any) => {
        let dy = 0
        try { const d = e.get_scroll_deltas?.(); if (d && d[0]) dy = d[2] } catch {}
        if (!dy) { try { const dir = e.get_scroll_direction?.()[1]; dy = dir === Gdk.ScrollDirection.UP ? -1 : dir === Gdk.ScrollDirection.DOWN ? 1 : 0 } catch {} }
        scrollOffset += dy * 40; clampScroll(); kick(); return true
    })
    const evt = new Widget.EventBox({ child: area })
    const box = new Widget.Box({ className: "capri-chat-wrap", child: evt })
    try { box.set_margin_top(156); box.set_margin_left(18) } catch {}
    win = new Widget.Window({
        application: App, name: "capri-chat", namespace: "capri-chat", className: "capri-chat",
        anchor: Astal.WindowAnchor.TOP | Astal.WindowAnchor.LEFT, layer: Astal.Layer.OVERLAY, exclusivity: Astal.Exclusivity.IGNORE,
        keymode: Astal.Keymode.EXCLUSIVE, visible: false, child: box,
    })
    win.connect("key-press-event", (_w: any, e: any) => onKey(e))
    win.connect("realize", applyInput); win.connect("map", applyInput); timeout(120, applyInput)
    return win
}
