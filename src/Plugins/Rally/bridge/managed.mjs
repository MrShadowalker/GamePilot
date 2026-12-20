import { spawn } from 'node:child_process'

// Call after the recorder publishes its first active heartbeat.
export function attachManagedRecorder(root, socket, stop, input = process.stdin, launch = spawn) {
  let closed = false
  function release() {
    if (closed) return
    closed = true
    input.destroy()
  }
  function finish() {
    if (closed) return
    release()
    stop()
  }
  socket.once('close', release)
  input.once('end', finish).once('error', finish).resume()
  launch(process.execPath, ['training-report.mjs', '--watch'], {
    cwd: root, windowsHide: true, stdio: 'ignore'
  }).unref()
}
