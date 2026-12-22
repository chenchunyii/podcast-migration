# frontend

Frontend for the podcast transcript site: React 19 + Vite + TypeScript. The only runtime dependency besides React is `react-router`.

## Development

```bash
npm install
npm run dev:mock                                   # fake data; no backend needed
API_PROXY_TARGET=http://localhost:5xxx npm run dev # real API (the port from `dotnet run`)
npm run build                                      # type-check + production build into dist/
npm run lint
```

- In `dev` mode, Vite proxies `/api` to the backend, mimicking the same-origin proxy nginx does in production, so the backend needs no CORS.
- In `dev:mock` mode, `src/api/mock.ts` produces 47 fake episodes plus a 5-minute silent WAV generated in the browser, so seeking and highlighting work offline.
  - The mock deliberately includes the edge cases: episodes with no episode number, no transcript, gaps between segments, and a 404.
  - It is loaded with a dynamic import, so it is not bundled into the production build.

## Architecture

### Directory layout

```
src/
├─ main.tsx                 # entry point: BrowserRouter
├─ App.tsx                  # site header + routes
├─ api/
│   ├─ types.ts             # DTO types matching docs/api.md
│   ├─ client.ts            # every fetch lives here; mock switching, ProblemDetails errors
│   └─ mock.ts              # fake data for development
├─ hooks/
│   ├─ useAsync.ts          # minimal data fetching (loading / success / error + cancellation)
│   └─ useActiveSegment.ts  # watches <audio> and returns the index of the segment to highlight
├─ lib/
│   ├─ findActiveSegment.ts # binary search (pure function)
│   └─ time.ts              # UTC → Asia/Taipei, ms → 01:02:03
├─ components/
│   └─ Transcript.tsx       # transcript list: highlighting, auto-scroll, click-to-seek
└─ pages/
    ├─ EpisodeListPage.tsx  # /           list + pagination
    └─ EpisodePage.tsx      # /episode/:id  player + transcript
```

Dependencies point one way: `pages → components / hooks → lib / api`. Pages never call `fetch` directly, so when the API spec changes only `api/` needs to change.

### Splitting the components on the episode page

```
EpisodePage            fetches data, handles loading / error / 404
└─ EpisodeView         state owner: holds the <audio> ref; defines seek()
   ├─ <audio>          native player (preload="metadata")
   └─ Transcript       display + highlighting + auto-scroll; doesn't know <audio> exists
      └─ SegmentRow×N  a single segment (React.memo)
```

- **Data flows down, events flow up**: `EpisodeView` passes `activeIndex` down to `Transcript`. When a timestamp is clicked, `Transcript` reports up through `onSeek(segment)`, and `EpisodeView` actually changes `audio.currentTime`.
  This keeps `Transcript` reusable (with a different player or in tests) and keeps all control of `<audio>` in one place.
- `<EpisodeView key={id}>`: switching episodes rebuilds the whole player, so no playback state from the previous episode is left behind.

### State management: why there is no Redux or Context

| State | Where it lives | Why |
|---|---|---|
| API data | `useAsync` (component-local) | two pages, no shared data; a cache layer isn't worth it |
| Current page | the URL `?page=2` | refresh, back, and shared links all land on the same page |
| Playback time | **inside the `<audio>` element**, not in React | the browser already manages it, so there is no second copy to sync |
| Highlighted segment | `useActiveSegment` state | updated only when the **index changes** |
| Whether auto-follow is on | `Transcript` state | only it needs this |

`useAsync` is a minimal replacement for TanStack Query:
- It takes a `key` (`episode:12`) and refetches when the key changes. The previous request is cancelled with an `AbortController`, which prevents a race condition where a slow old response overwrites a newer one.
- "Loading" is **derived** (the stored result isn't for this key), not kept in its own state, which saves a render.
- State is a discriminated union, so TypeScript guarantees `data` exists when `status === 'success'`.

### Seeking and the highlight algorithm

**Seeking** (`EpisodeView.seek`):

```ts
audio.currentTime = (segment.startMs + offsetMs) / 1000
audio.play()
```

**Highlighting** (`useActiveSegment` + `findActiveSegment`):

1. Listen to `<audio>`'s `timeupdate` (about 4 times a second) and `seeked` (`timeupdate` may not fire when you drag the progress bar while paused).
2. Subtitle time `t = currentTime * 1000 - offsetMs`.
3. **Binary search** for the last segment with `startMs <= t`: O(log n). Even a 2-hour episode with ~2,000 segments needs only about 11 comparisons.
4. Edge cases: before the first segment → no highlight; **in a gap between two segments, keep the previous one highlighted** (avoids flicker); past the end of the last segment → no highlight.
5. Call `setState` only when the result changes. React skips the render for an identical value, so on average there is one render every few seconds, not 4 per second.

**Performance (and battery):**
- `currentTime` is not stored in state, which avoids re-rendering the whole page 4 times a second.
- `SegmentRow` uses `React.memo` and `onSeek` is held stable with `useCallback`. When the highlight moves, only 2 of the thousand-plus rows re-render.
- The CSS `content-visibility: auto` skips layout and painting for rows off screen.
- No `requestAnimationFrame` polling (60 times a second): a 250 ms error isn't noticeable for a transcript, so it isn't worth the battery.

**Auto-scroll** (`Transcript`):
- When the highlight moves, `scrollIntoView({ block: 'center', behavior: 'smooth' })`.
- When the user **scrolls themselves** (wheel, touch, PageUp/Down), auto-follow pauses and a "back to the current segment" button appears; clicking it, or clicking any timestamp, resumes following.
  - It deliberately doesn't listen to the `scroll` event, because the program's own `scrollIntoView` fires it too and you can't tell who did the scrolling.
- While the tab is in the background (`document.hidden`) it doesn't scroll; it catches up once when you switch back.

### Time zone

- The API returns UTC ISO 8601 (with `Z`); display uses `Intl.DateTimeFormat` with `timeZone: 'Asia/Taipei'`, so it doesn't depend on the viewer's computer time zone.
- Safeguard: if a time string has no time-zone marker (a DateTime that EF Core read from MySQL is `Unspecified`, so it's easy to output one without the `Z`), the `Z` is added before parsing. Otherwise JS treats it as local time and the result is 8 hours off.

### Design choices

- **react-router**: the only extra package, handling `/` and `/episode/:id`.
- **No TanStack Query**: only two read-only GETs; a hand-written `useAsync` of about 30 lines is enough, and you can explain how it works line by line.
- **No CSS framework**: plain CSS plus CSS variables (`--bg`, `--accent`…) for the dark theme. Adding a light mode later only means overriding one set of variables.
- **No SSR**: no SEO is needed, so a static SPA is simplest to deploy (nginx just serves the files).

## Deployment (nginx)

- `nginx/Dockerfile`: a multi-stage build. Stage one builds with `node:24-alpine`; stage two copies only `dist/` into `nginx:stable-alpine`, so the final image contains no Node.
  The build context is the **repo root**: `docker build -f nginx/Dockerfile .`
- `nginx/Dockerfile.dockerignore`: an ignore file that applies only to this image; it leaves out `node_modules` and the backend code.
- `nginx/default.conf`:
  - `try_files $uri $uri/ /index.html`: SPA routes such as `/episode/12` fall back to `index.html`.
  - `/api/` → `api:8080`, with the address resolved at request time through Docker DNS (`resolver 127.0.0.11` plus a variable), so nginx doesn't fail to start because api isn't up yet, and doesn't keep using the old IP after api is recreated.
  - `/assets/` files carry a content hash in their names, so they are cached long-term (immutable); `index.html` uses `no-cache`, so a new deploy takes effect immediately.
  - gzip enabled.
