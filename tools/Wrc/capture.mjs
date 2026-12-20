// One stage per file. Run manually, with an explicitly selected loopback port.
import dgram from 'node:dgram'
import fs from 'node:fs'
import path from 'node:path'

const [, , portText, target] = process.argv
const port = Number(portText)
if (!Number.isInteger(port) || port < 1024 || port > 65535 || port === 20777 ||
    !target || path.extname(target).toLowerCase() !== '.wrcbin') {
  throw Error('Usage: node tools/Wrc/capture.mjs <port other than 20777> <new file.wrcbin>')
}
const socket = dgram.createSocket('udp4')
let fd, count = 0, skipped = 0, previous, lastTime = 0, length, done = false
function finish(error) {
  if (done) return
  done = true
  if (fd !== undefined) fs.closeSync(fd)
  try { socket.close() } catch {}
  if (error) { console.error(error.message); process.exitCode = 1 }
  console.log('Saved packets:', count, 'Dropped duplicates or late packets:', skipped)
}
socket.on('error', finish)
socket.on('message', packet => {
  if (done) return
  try {
    if (packet.length !== 237) throw Error('Expected a 237-byte wrc session_update')
    const uid = packet.readBigUInt64LE()
    if (uid <= previous) { skipped++; return }
    const time = packet.readFloatLE(217)
    const metres = packet.readDoubleLE(229)
    if (!Number.isFinite(time) || !Number.isFinite(metres) || metres <= 0 || time < 0) return
    if ((length !== undefined && metres !== length) || time < lastTime) return finish()
    if ((count + 1) * 237 > 64 * 1024 * 1024) throw Error('64 MiB import limit reached')
    fd ??= fs.openSync(target, 'wx')
    if (fs.writeSync(fd, packet) !== packet.length) throw Error('Incomplete packet write')
    count++
    previous = uid
    lastTime = time
    length = metres
  } catch (error) { finish(error) }
})
process.once('SIGINT', () => finish())
socket.bind({ address: '127.0.0.1', port, exclusive: true }, () => {
  console.log('Listening on loopback', port, 'for one WRC stage. Ctrl+C to finish.')
})
