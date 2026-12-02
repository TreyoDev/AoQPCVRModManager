// Who may use /admin/api: only a request that carries the Worker's ADMIN_TOKEN secret, the same way the leaderboard
// server (aoqlb.treyo.dev) does it:
//
//   Authorization: Bearer <ADMIN_TOKEN>
//
// The token is a Worker secret (`npx wrangler secret put ADMIN_TOKEN`, locally .dev.vars). Without it nothing is ever
// admitted, so a deploy that never set the secret has no usable admin API. The panel's static files (public/admin/)
// are public but do nothing without the token: the panel asks for it and keeps it in the browser only.

const MIN_TOKEN = 16;   // refuse to run with a guessable secret

/** Returns { email } (the name written to the change log) for an admitted request, else null. Never throws. */
export async function admin(request, env) {
  try {
    const secret = String(env.ADMIN_TOKEN || "");
    if (secret.length < MIN_TOKEN) return null;
    const enc = new TextEncoder();
    // compare digests: equal length whatever was sent, and no early exit on the first wrong byte
    const [got, want] = await Promise.all([
      crypto.subtle.digest("SHA-256", enc.encode(request.headers.get("Authorization") || "")),
      crypto.subtle.digest("SHA-256", enc.encode(`Bearer ${secret}`)),
    ]);
    const a = new Uint8Array(got), b = new Uint8Array(want);
    let diff = 0;
    for (let i = 0; i < a.length; i++) diff |= a[i] ^ b[i];
    return diff === 0 ? { email: "admin" } : null;
  } catch {
    return null;
  }
}
