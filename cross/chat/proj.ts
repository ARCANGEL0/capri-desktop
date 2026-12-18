export type RGB = [number, number, number]
type Ctx = any
const D2R = Math.PI / 180

export interface Plane {
    project: (u: number, v: number) => [number, number]
    scaleAt: (u: number, v: number) => number
    angleAt: (u: number, v: number) => number
    width: number
    height: number
}

export const makePlane = (o: { w: number; h: number; yaw: number; pitch: number; roll: number; focal: number; dist: number; pad: number }): Plane => {
    const cosY = Math.cos(o.yaw * D2R), sinY = Math.sin(o.yaw * D2R)
    const cosP = Math.cos(o.pitch * D2R), sinP = Math.sin(o.pitch * D2R)
    const cosR = Math.cos(o.roll * D2R), sinR = Math.sin(o.roll * D2R)
    const cx = o.w / 2, cy = o.h / 2
    const toCam = (u: number, v: number): [number, number, number] => {
        const lx = u - cx, ly = v - cy
        const x = lx * cosY, z = -lx * sinY
        return [x, ly * cosP - z * sinP, ly * sinP + z * cosP + o.dist]
    }
    const raw = (u: number, v: number): [number, number] => {
        const [X, Y, Z] = toCam(u, v)
        const sx = o.focal * X / Z, sy = o.focal * Y / Z
        return [sx * cosR - sy * sinR, sx * sinR + sy * cosR]
    }
    const corners = [[0, 0], [o.w, 0], [o.w, o.h], [0, o.h]].map(([u, v]) => raw(u, v))
    const xs = corners.map(c => c[0]), ys = corners.map(c => c[1])
    const minX = Math.min(...xs), minY = Math.min(...ys), maxX = Math.max(...xs), maxY = Math.max(...ys)
    const project = (u: number, v: number): [number, number] => { const [x, y] = raw(u, v); return [x + o.pad - minX, y + o.pad - minY] }
    const centreZ = toCam(cx, cy)[2]
    return {
        project,
        scaleAt: (u, v) => centreZ / toCam(u, v)[2],
        angleAt: (u, v) => { const [ax, ay] = project(u, v), [bx, by] = project(u + 10, v); return Math.atan2(by - ay, bx - ax) },
        width: Math.ceil(maxX - minX + o.pad * 2),
        height: Math.ceil(maxY - minY + o.pad * 2),
    }
}

const ink = (ctx: Ctx, c: RGB, a: number) => ctx.setSourceRGBA(c[0] / 255, c[1] / 255, c[2] / 255, a)

export const trace = (ctx: Ctx, pl: Plane, pts: [number, number][]) => {
    ctx.newPath()
    pts.forEach(([u, v], i) => { const [x, y] = pl.project(u, v); i ? ctx.lineTo(x, y) : ctx.moveTo(x, y) })
    ctx.closePath()
}

export const fillQuad = (ctx: Ctx, pl: Plane, u0: number, v0: number, u1: number, v1: number, c: RGB, a: number) => {
    trace(ctx, pl, [[u0, v0], [u1, v0], [u1, v1], [u0, v1]]); ink(ctx, c, a); ctx.fill()
}

export const strokePath = (ctx: Ctx, pl: Plane, pts: [number, number][], c: RGB, a: number, width: number) => {
    ctx.newPath()
    pts.forEach(([u, v], i) => { const [x, y] = pl.project(u, v); i ? ctx.lineTo(x, y) : ctx.moveTo(x, y) })
    ink(ctx, c, a); ctx.setLineWidth(width); ctx.stroke()
}

export const widthOf = (ctx: Ctx, text: string, font: string, size: number, bold = false) => {
    ctx.save(); ctx.selectFontFace(font, 0, bold ? 1 : 0); ctx.setFontSize(size)
    const w = ctx.textExtents(text).width
    ctx.restore()
    return w
}

export const fitSize = (ctx: Ctx, text: string, font: string, size: number, max: number, bold = false) => {
    const w = widthOf(ctx, text, font, size, bold)
    return w > max ? Math.max(8, size * max / w) : size
}

export const tiltText = (ctx: Ctx, pl: Plane, u: number, v: number, text: string, font: string, size: number, c: RGB, a: number,
    o: { bold?: boolean; align?: "l" | "r" | "c"; glow?: number; bloom?: number; extraRotate?: number } = {}) => {
    if (!text || a <= 0) return
    const [sx, sy] = pl.project(u, v)
    const s = pl.scaleAt(u, v)
    const [r, g, b] = [c[0] / 255, c[1] / 255, c[2] / 255]
    ctx.save()
    ctx.translate(sx, sy); ctx.rotate(pl.angleAt(u, v) + (o.extraRotate || 0)); ctx.scale(s, s)
    ctx.selectFontFace(font, 0, o.bold ? 1 : 0); ctx.setFontSize(size)
    const w = ctx.textExtents(text).width
    const ox = o.align === "r" ? -w : o.align === "c" ? -w / 2 : 0
    const show = (x: number, y: number) => { ctx.moveTo(x, y); ctx.showText(text) }
    const bloom = o.bloom || 0
    if (bloom > 0) {
        ctx.setOperator(12)
        for (const [rad, ba] of [[2.5, 0.05], [4.5, 0.034], [7, 0.02], [10, 0.012]] as const)
            for (let k = 0; k < 8; k++) { const t = k / 8 * Math.PI * 2; ctx.setSourceRGBA(r, g, b, ba * bloom); show(ox + Math.cos(t) * rad, Math.sin(t) * rad) }
        ctx.setOperator(2)
    }
    const glow = o.glow || 0.25
    ctx.setOperator(12)
    for (const [dx, dy, ga] of [[-1.2, 0, 0.12], [1.2, 0, 0.12], [0, -1.2, 0.12], [0, 1.2, 0.12], [-0.8, -0.8, 0.08], [0.8, -0.8, 0.08], [-0.8, 0.8, 0.08], [0.8, 0.8, 0.08]] as const) {
        ctx.setSourceRGBA(r, g, b, ga * glow * 2); show(ox + dx, dy)
    }
    ctx.setOperator(2)
    ctx.setSourceRGBA(r, g, b, a); show(ox, 0)
    ctx.restore()
}

export const wordLines = (body: string, cpl: number) => {
    const out: string[] = []
    let line = ""
    for (const word of body.split(" ")) {
        let rest = word
        while (rest.length > cpl) {
            if (line) { out.push(line); line = "" }
            out.push(rest.slice(0, cpl)); rest = rest.slice(cpl)
        }
        if (!line) line = rest
        else if (line.length + 1 + rest.length <= cpl) line += " " + rest
        else { out.push(line); line = rest }
    }
    if (line || !out.length) out.push(line)
    return out
}
