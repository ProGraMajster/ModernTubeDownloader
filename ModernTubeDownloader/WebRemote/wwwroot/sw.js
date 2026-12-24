"use strict";

// The host substitutes the digest of the complete public shell into this script.
// Changing even one asset therefore causes the browser to install a new generation.
const revision = "__MTD_PUBLIC_REVISION__";
const cacheName = "mtd-remote-shell-" + revision;
const ownedCache = /^mtd-remote-shell-[a-f0-9]{64}$/;
const assets = new Map([
  ["/", "text/html"],
  ["/app.css", "text/css"],
  ["/remote-queue.css", "text/css"],
  ["/time-input.css", "text/css"],
  ["/time-input.js", "text/javascript"],
  ["/i18n.js", "text/javascript"],
  ["/support.js", "text/javascript"],
  ["/app.js", "text/javascript"],
  ["/locales.json", "application/json"],
  ["/manifest.webmanifest", "application/manifest+json"],
  ["/icon-192.png", "image/png"],
  ["/icon-512.png", "image/png"],
  ["/icon-maskable-512.png", "image/png"]
].map(([path, type]) => [self.location.origin + path, type]));

function isPublicAsset(url, response) {
  if (!response || response.type !== "basic" || response.status !== 200 || response.redirected ||
      response.url !== url || response.headers.get("X-MTD-Public-Revision") !== revision ||
      response.headers.has("Set-Cookie") || response.headers.has("Content-Range")) return false;
  const type = response.headers.get("Content-Type")?.split(";")[0].trim().toLowerCase();
  const directives = (response.headers.get("Cache-Control") || "").toLowerCase().split(",")
    .map(value => value.split("=")[0].trim());
  const vary = (response.headers.get("Vary") || "").toLowerCase().split(",").map(value => value.trim());
  return type === assets.get(url) && directives.includes("public") &&
    !directives.some(name => name === "no-store" || name === "private") &&
    !vary.some(name => name === "*" || name === "authorization" || name === "cookie");
}

function publicFetch(url) {
  // Never reuse a navigation request, its headers, referrer, or session credentials.
  return fetch(url, {
    method: "GET", credentials: "omit", mode: "same-origin", redirect: "error",
    cache: "no-store", referrerPolicy: "no-referrer"
  });
}

async function installShell() {
  if (!ownedCache.test(cacheName)) throw new Error("Missing public shell revision");
  const entries = await Promise.all([...assets.keys()].map(async url => {
    const response = await publicFetch(url);
    if (!isPublicAsset(url, response)) throw new Error("Invalid public shell response");
    return [url, response];
  }));
  const existed = await caches.has(cacheName);
  const cache = await caches.open(cacheName);
  try {
    for (const [url, response] of entries) await cache.put(url, response);
  } catch (error) {
    if (!existed) await caches.delete(cacheName);
    throw error;
  }
}

async function activateShell() {
  const current = await caches.open(cacheName);
  for (const url of assets.keys()) {
    if (!isPublicAsset(url, await current.match(url))) throw new Error("Incomplete public shell");
  }
  for (const name of await caches.keys()) {
    if (name !== cacheName && ownedCache.test(name)) await caches.delete(name);
  }
  await self.clients.claim();
}

async function serveAsset(url) {
  try {
    const cached = await caches.match(url, { cacheName });
    if (isPublicAsset(url, cached)) return cached;
  } catch { /* Storage can be disabled or evicted while the page is open. */ }
  // Only installShell can populate the cache. An online miss uses the network.
  return publicFetch(url);
}

// Leave an update waiting while an older window may still be editing a command.
self.addEventListener("install", event => event.waitUntil(installShell()));
self.addEventListener("activate", event => event.waitUntil(activateShell()));
self.addEventListener("fetch", event => {
  const request = event.request;
  if (request.method !== "GET" || !assets.has(request.url) ||
      request.headers.has("Authorization") || request.headers.has("Cookie") || request.headers.has("Range")) return;
  event.respondWith(serveAsset(request.url));
});
