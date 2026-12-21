'use strict'

/**
 * static files (404.html, sw.js, conf.js)
 */
const ASSET_URL = 'https://hunshcn.github.io/gh-proxy/'
// 前缀，如果自定义路由为example.com/gh/*，将PREFIX改为 '/gh/'，注意，少一个杠都会错！
const PREFIX = '/'
// 分支文件使用jsDelivr镜像的开关，0为关闭，默认关闭
const Config = {
    jsdelivr: 0
}

const whiteList = [] // 白名单，路径里面有包含字符的才会通过，e.g. ['/username/']

// 默认 User-Agent，避免客户端 User-Agent 异常导致 GitHub 拒绝请求
const DEFAULT_UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36'

// 缓存 TTL（秒），仅对 GET 请求有效
const CACHE_TTL = {
    IMMUTABLE: 86400, // release/archive/tag — 不可变，缓存 1 天
    CLIENT_ERROR: 60,  // 4xx 缓存 1 分钟（避免频繁打到 GitHub）
}
// 缓存键必须使用 http(s) 方案：Request 构造器不接受自定义 scheme
const CACHE_KEY_PREFIX = 'https://gh-proxy-cache.internal/'

// 写入缓存前需要把响应完整读入内存（缓存与客户端不能共用同一条 body 流），
// 因此只缓存小响应；超过该大小直接流式透传，既省内存又不抬高首字节延迟
const CACHE_MAX_BODY = 2 * 1024 * 1024

// 429 时降级的上游镜像列表（按顺序尝试）
// 每个镜像支持 {host} 占位符，会被替换为原始 host
const FALLBACK_MIRRORS = [
    '', // 第一项为空表示继续重试原地址
    // 用户可自行添加镜像，如:
    // 'https://ghproxy.net/{host}/',
    // 'https://mirror.ghproxy.com/{host}/',
]

/** @type {ResponseInit} */
const PREFLIGHT_INIT = {
    status: 204,
    headers: new Headers({
        'access-control-allow-origin': '*',
        'access-control-allow-methods': 'GET,POST,PUT,PATCH,TRACE,DELETE,HEAD,OPTIONS',
        'access-control-max-age': '1728000',
    }),
}


const exp1 = /^(?:https?:\/\/)?github\.com\/.+?\/.+?\/(?:releases|archive)\/.*$/i
const exp2 = /^(?:https?:\/\/)?github\.com\/.+?\/.+?\/(?:blob|raw)\/.*$/i
const exp3 = /^(?:https?:\/\/)?github\.com\/.+?\/.+?\/(?:info|git-).*$/i
const exp4 = /^(?:https?:\/\/)?raw\.(?:githubusercontent|github)\.com\/.+?\/.+?\/.+?\/.+$/i
const exp5 = /^(?:https?:\/\/)?gist\.(?:githubusercontent|github)\.com\/.+?\/.+?\/.+$/i
const exp6 = /^(?:https?:\/\/)?github\.com\/.+?\/.+?\/tags.*$/i

/**
 * @param {any} body
 * @param {number} status
 * @param {Object<string, string>} headers
 */
function makeRes(body, status = 200, headers = {}) {
    headers['access-control-allow-origin'] = '*'
    return new Response(body, { status, headers })
}


/**
 * @param {string} urlStr
 */
function newUrl(urlStr) {
    try {
        return new URL(urlStr)
    } catch (err) {
        return null
    }
}


addEventListener('fetch', e => {
    const ret = fetchHandler(e)
        .catch(err => {
            // 堆栈只打到日志（wrangler tail 可看），回给客户端一行摘要
            console.error('cfworker error:', (err && (err.stack || err)) || err)
            return makeRes('cfworker error: ' + ((err && err.message) || err), 502)
        })
    e.respondWith(ret)
})


function checkUrl(u) {
    for (let i of [exp1, exp2, exp3, exp4, exp5, exp6]) {
        if (u.search(i) === 0) {
            return true
        }
    }
    return false
}


/**
 * 将 GitHub blob/raw URL 转换为 jsDelivr CDN URL
 * @param {string} url
 * @returns {string}
 */
function toJsDelivrUrl(url) {
    return url
        .replace('/blob/', '@')
        .replace(/^(?:https?:\/\/)?github\.com/, 'https://cdn.jsdelivr.net/gh')
        .replace(/^(?:https?:\/\/)?raw\.(?:githubusercontent|github)\.com/, 'https://cdn.jsdelivr.net/gh')
        // raw 路径: /user/repo/branch/file -> /user/repo@branch/file
        .replace(/(?<=gh\/.+?\/.+?)\/(.+?\/)/, '@$1')
}


/**
 * 构建缓存键
 * @param {string} url
 * @returns {Request}
 */
function cacheKey(url) {
    return new Request(CACHE_KEY_PREFIX + encodeURIComponent(url))
}


/**
 * 尝试从缓存获取响应
 * @param {string} url
 * @returns {Promise<Response|null>}
 */
async function cacheMatch(url) {
    try {
        const cache = caches.default
        return await cache.match(cacheKey(url))
    } catch {
        return null
    }
}


/**
 * 将响应存入缓存
 * @param {FetchEvent|null} ctx 用于 waitUntil，避免响应结束后写入被中断
 * @param {string} url
 * @param {Response} response
 * @param {number} ttl
 */
function cachePut(ctx, url, response, ttl) {
    try {
        const cache = caches.default
        const headers = new Headers(response.headers)
        headers.set('Cache-Control', `public, max-age=${ttl}`)
        headers.set('CF-Cache-Status', 'HIT')
        const cached = new Response(response.body, {
            status: response.status,
            statusText: response.statusText,
            headers,
        })
        const put = cache.put(cacheKey(url), cached).catch(() => {
            // 缓存写入失败不影响主流程
        })
        // 必须挂到 ctx.waitUntil，否则响应返回后写入会被取消
        if (ctx && typeof ctx.waitUntil === 'function') {
            ctx.waitUntil(put)
        }
        return put
    } catch {
        return Promise.resolve()
    }
}


/**
 * 根据 URL 判断缓存时长，返回 0 表示不缓存
 * release/archive/tags/gist → 发布后不可变，缓存 1 天
 * blob/raw → 内容可变，且瞬时重复请求已由 dedupedFetch 覆盖，不缓存
 * git-* / info/refs → 缓存会返回过期 ref，不缓存
 * @param {string} url
 * @returns {number}
 */
function getCacheTtl(url) {
    if (exp1.test(url) || exp5.test(url) || exp6.test(url)) {
        return CACHE_TTL.IMMUTABLE
    }
    return 0
}


// 内容不可变的资源（文件名/路径里带内容哈希）：交给 CF 边缘缓存，不必每次穿到 Fastly
const IMMUTABLE_RES = [
    // github.githubassets.com/assets/ 下的文件名都带内容哈希
    /^(?:https?:\/\/)?github\.githubassets\.com\/assets\//i,
    // raw.githubusercontent.com 用 commit SHA 固定内容
    /^(?:https?:\/\/)?raw\.githubusercontent\.com\/[^/]+\/[^/]+\/[0-9a-f]{40}\//i,
]

/**
 * @param {string} url
 * @returns {boolean}
 */
function isImmutable(url) {
    for (let re of IMMUTABLE_RES) {
        if (re.test(url)) return true
    }
    return false
}


// ==================== 并发请求去重 ====================
// 同一时间多人请求同一个 GitHub URL，只发一次请求到上游。
// 关键：Response 的 body 是一次性的，多个调用者拿同一个 Response 会抛
// 「ReadableStream is disturbed」，所以这里缓存的是字节（小响应），
// 每个调用者各自构造新的 Response；体积过大或长度未知的响应不共享，各自回源。
const inflightMap = new Map()
const DEDUPE_MAX_BODY = 2 * 1024 * 1024

/**
 * 对 GET 请求做并发去重：同一时刻相同 URL 只发一次 fetch
 * 带 Range 的请求不去重：分片响应是独立流，合并后多个请求会争抢同一个 body
 * @param {string} url
 * @param {RequestInit} reqInit
 * @returns {Promise<Response>}
 */
async function dedupedFetch(url, reqInit) {
    // 仅对无 Range 的 GET 请求去重
    if (reqInit.method !== 'GET' || reqInit.headers.has('range')) {
        return fetch(url, reqInit)
    }

    const key = `GET:${url}`
    let entry = inflightMap.get(key)
    const mine = !entry

    if (mine) {
        entry = (async () => {
            const res = await fetch(url, reqInit)
            const len = parseInt(res.headers.get('content-length') || '-1', 10)
            // 太大或长度未知（chunked）：无法安全复用，原样交给创建者
            if (!(len >= 0 && len <= DEDUPE_MAX_BODY)) return res
            // arrayBuffer() 拿到的是解码后的字节，原始 content-encoding / content-length
            // 已不适用，必须去掉，否则会把未压缩的 body 标成 br/gzip
            const body = await res.arrayBuffer()
            const headers = new Headers(res.headers)
            headers.delete('content-encoding')
            headers.delete('content-length')
            return { status: res.status, statusText: res.statusText, headers, body }
        })()
        inflightMap.set(key, entry)
        const drop = () => { if (inflightMap.get(key) === entry) inflightMap.delete(key) }
        entry.then(drop, drop)
    }

    const shared = await entry
    if (shared instanceof Response) {
        // 不可共享的结果只归创建者，后来的调用者自己发一次
        return mine ? shared : fetch(url, reqInit)
    }
    return new Response(shared.body, {
        status: shared.status,
        statusText: shared.statusText,
        headers: shared.headers,
    })
}


/**
 * 将镜像模板中的 {host} 和 {path} 替换为实际值
 * @param {string} template
 * @param {string} originalUrl
 * @returns {string}
 */
function applyMirror(template, originalUrl) {
    if (!template) return originalUrl
    const u = newUrl(originalUrl)
    if (!u) return originalUrl
    return template
        .replace('{host}', u.host)
        .replace('{path}', u.pathname + u.search)
}


/**
 * @param {FetchEvent} e
 */
async function fetchHandler(e) {
    const req = e.request
    const urlStr = req.url
    const urlObj = new URL(urlStr)
    let path = urlObj.searchParams.get('q')
    // 只对落地页（根路径）的搜索框生效；被代理的 URL 自带 ?q= 时不能当成搜索关键字，否则会自我重定向成死循环
    if (path && (urlObj.pathname === '/' || urlObj.pathname === '')) {
        let q = path.trim()
        const isUrl = /^https?:\/\//i.test(q) || /^(?:github\.com|raw\.githubusercontent\.com|gist\.githubusercontent\.com|gist\.github\.com)\//i.test(q)
        if (!isUrl) {
            // 不是链接：当成搜索关键字，直接去 GitHub 搜索，避免再跳到本域名的裸路径
            return Response.redirect('https://github.com/search?q=' + encodeURIComponent(q) + '&type=repositories', 302)
        }
        if (!/^https?:\/\//i.test(q)) q = 'https://' + q
        return Response.redirect('https://' + urlObj.host + PREFIX + q, 302)
    }
    // cfworker 会把路径中的 `//` 合并成 `/`
    path = urlObj.href.slice(urlObj.origin.length + PREFIX.length).replace(/^https?:\/+/, 'https://')
    if (path.search(exp1) === 0 || path.search(exp5) === 0 || path.search(exp6) === 0 || path.search(exp3) === 0) {
        return httpHandler(req, path, e)
    } else if (path.search(exp2) === 0) {
        if (Config.jsdelivr) {
            return Response.redirect(toJsDelivrUrl(path), 302)
        } else {
            path = path.replace('/blob/', '/raw/')
            return httpHandler(req, path, e)
        }
    } else if (path.search(exp4) === 0) {
        if (Config.jsdelivr) {
            return Response.redirect(toJsDelivrUrl(path), 302)
        }
        else {
            return httpHandler(req, path, e)
        }
    } else if (/^(?:https?:\/\/)?(?:[\w-]+\.)*(?:github\.com|githubusercontent\.com|githubassets\.com|githubcopilot\.com)(?:\/|$)/i.test(path)) {
        // 通用 GitHub 域名代理（api / codeload / gist / assets / objects / avatars / media 等）
        return httpHandler(req, path, e)
    } else {
        // 裸路径（例如直接在本域名下搜索/访问）：跳回 github.com，避免落到静态站 404
        let raw = path.replace(/^\/+/, '')
        try { raw = decodeURIComponent(raw) } catch (err) { }
        if (raw && raw.indexOf('://') < 0) {
            if (raw.indexOf('/') < 0) {
                return Response.redirect('https://github.com/search?q=' + encodeURIComponent(raw) + '&type=repositories', 302)
            }
            return Response.redirect('https://github.com/' + raw, 302)
        }
        return fetch(ASSET_URL + path)
    }
}


/**
 * @param {Request} req
 * @param {string} pathname
 */
async function httpHandler(req, pathname, ctx) {
    const reqHdrRaw = req.headers

    // preflight
    if (req.method === 'OPTIONS' &&
        reqHdrRaw.has('access-control-request-headers')
    ) {
        return new Response(null, PREFLIGHT_INIT)
    }

    const reqHdrNew = new Headers(reqHdrRaw)

    // 设置默认 User-Agent，避免客户端 User-Agent 异常导致 GitHub 拒绝请求
    if (!reqHdrNew.has('User-Agent')) {
        reqHdrNew.set('User-Agent', DEFAULT_UA)
    }

    let urlStr = pathname
    let flag = !Boolean(whiteList.length)
    for (let i of whiteList) {
        if (urlStr.includes(i)) {
            flag = true
            break
        }
    }
    if (!flag) {
        return new Response("blocked", { status: 403 })
    }
    if (urlStr.search(/^https?:\/\//) !== 0) {
        urlStr = 'https://' + urlStr
    }
    const urlObj = newUrl(urlStr)
    if (!urlObj) {
        return new Response("invalid url", { status: 400 })
    }

    // WebSocket 升级：不参与缓存与并发去重，直接透传上游的 101
    if ((reqHdrRaw.get('upgrade') || '').toLowerCase() === 'websocket') {
        return wsProxy(urlObj, reqHdrNew)
    }

    /** @type {RequestInit} */
    const reqInit = {
        method: req.method,
        headers: reqHdrNew,
        redirect: 'manual',
        // GET/HEAD 请求 body 为 null，避免非 GET 请求 body stream 被重复消费
        body: ['GET', 'HEAD'].includes(req.method) ? null : req.body
    }

    // 只有会写进 Cache API 的 URL 才值得查一次缓存；githubassets 这类不可变资源
    // 由 CF 边缘缓存兜住，查一次假 host 的 Cache API 纯属浪费 CPU
    // Range 请求必须回源，缓存键不区分字节区间
    if (req.method === 'GET' && !reqHdrRaw.has('range') && getCacheTtl(urlStr) > 0) {
        const cached = await cacheMatch(urlStr)
        if (cached) {
            return new Response(cached.body, {
                status: cached.status,
                headers: cached.headers,
            })
        }
    }

    return proxy(urlObj, reqInit, urlStr, req, ctx)
}


/**
 * 将 GitHub release/archive URL 转换为 jsDelivr 等效 URL
 * @param {string} url
 * @returns {string|null}
 */
function releaseToJsDelivr(url) {
    // archive: /user/repo/archive/refs/tags/v1.0.0.tar.gz → jsDelivr
    // releases/download: 不支持 jsDelivr
    const match = url.match(/github\.com\/(.+?)\/(.+?)\/archive\/(.+)/i)
    if (match) {
        const [, user, repo, ref] = match
        return `https://cdn.jsdelivr.net/gh/${user}/${repo}@${ref.replace(/^(refs\/tags\/|refs\/heads\/)/, '')}`
    }
    return null
}


/**
 * WebSocket 透传：带 Upgrade 头 fetch 上游时，运行时把 101 放在 res.webSocket 里，
 * 必须用 new Response(null, {status:101, webSocket}) 交回客户端；
 * 走 proxy() 的 new Response(res.body, {status:101}) 会抛 TypeError 变成 502。
 * @param {URL} urlObj
 * @param {Headers} headers
 */
async function wsProxy(urlObj, headers) {
    const init = new Headers(headers)
    init.delete('host')
    init.delete('content-length')
    init.set('upgrade', 'websocket')
    init.set('connection', 'Upgrade')

    let res
    try {
        res = await fetch(urlObj.href, { method: 'GET', headers: init, redirect: 'manual' })
    } catch (err) {
        console.error('ws fetch error:', (err && (err.stack || err)) || err)
        return new Response('websocket proxy error: ' + ((err && err.message) || err), { status: 502 })
    }

    if (res.webSocket) {
        const hdr = {}
        const proto = res.headers.get('sec-websocket-protocol')
        if (proto) hdr['sec-websocket-protocol'] = proto
        return new Response(null, { status: 101, webSocket: res.webSocket, headers: hdr })
    }

    // 上游未升级（401/404 等）：原样返回，状态码必须在 200..599 之内
    const status = res.status >= 200 && res.status <= 599 ? res.status : 502
    return new Response(res.body, { status, headers: res.headers })
}


/**
 *
 * @param {URL} urlObj
 * @param {RequestInit} reqInit
 * @param {string} originalUrl
 * @param {Request} originalReq
 * @param {FetchEvent} ctx
 * @param {number} retries
 * @param {number} mirrorIndex
 */
async function proxy(urlObj, reqInit, originalUrl, originalReq, ctx, retries = 3, mirrorIndex = 0) {
    if (!urlObj) {
        return new Response("invalid url", { status: 400 })
    }

    // 设置合理的 User-Agent，避免被限流
    if (!reqInit.headers.has('User-Agent')) {
        reqInit.headers.set('User-Agent', DEFAULT_UA)
    }

    // 不可变资源让 CF 边缘缓存子请求：冷 URL 第二次起直接在边缘命中，不再穿到 Fastly
    // （不写 Cache API，避免为写缓存把整个 body 读进内存、抬高首字节时间）
    if (reqInit.method === 'GET' && !reqInit.headers.has('range') && isImmutable(urlObj.href)) {
        reqInit = Object.assign({}, reqInit, {
            cf: { cacheEverything: true, cacheTtl: CACHE_TTL.IMMUTABLE },
        })
    }

    // 使用去重 fetch（仅 GET 请求会合并并发）
    const res = await dedupedFetch(urlObj.href, reqInit)
    const resHdrOld = res.headers
    const resHdrNew = new Headers(resHdrOld)

    const status = res.status

    // 兜底：101 无法用 new Response(body,{status}) 构造（会抛 TypeError 变 502）
    if (status === 101) {
        if (res.webSocket) {
            return new Response(null, { status: 101, webSocket: res.webSocket })
        }
        return new Response('websocket upgrade not supported', { status: 502 })
    }

    // 429 Too Many Requests — 自动重试（指数退避）+ 降级到镜像
    if (status === 429 && retries > 0) {
        // 优先尝试降级到 jsDelivr（blob/raw 链接）
        if (retries <= 1 && originalUrl && Config.jsdelivr === 0) {
            const jsdUrl = toJsDelivrUrl(originalUrl)
            if (jsdUrl !== originalUrl) {
                return httpHandler(originalReq, jsdUrl, ctx)
            }
        }

        // 尝试下一个镜像（FALLBACK_MIRRORS 列表）
        const nextMirrorIndex = mirrorIndex + 1
        if (nextMirrorIndex < FALLBACK_MIRRORS.length) {
            const mirrorUrl = applyMirror(FALLBACK_MIRRORS[nextMirrorIndex], originalUrl)
            if (mirrorUrl !== originalUrl) {
                const mirrorUrlObj = newUrl(mirrorUrl)
                if (mirrorUrlObj) {
                    const delay = Math.min(1000 * (nextMirrorIndex + 1), 3000)
                    await new Promise(r => setTimeout(r, delay))
                    return proxy(mirrorUrlObj, reqInit, originalUrl, originalReq, ctx, retries, nextMirrorIndex)
                }
            }
        }

        // 指数退避重试原地址
        const retryAfter = parseInt(resHdrOld.get('Retry-After') || '2', 10)
        const delay = Math.min(Math.pow(2, 4 - retries) * 1000, retryAfter * 1000)
        await new Promise(r => setTimeout(r, delay))
        return proxy(urlObj, reqInit, originalUrl, originalReq, ctx, retries - 1, mirrorIndex)
    }

    // 502/503：上游边缘临时故障（Fastly/CF 抖动），GET 无 body 时退避重试一次
    if ((status === 502 || status === 503) && retries > 0 &&
        reqInit.method === 'GET' && reqInit.body == null) {
        await new Promise(r => setTimeout(r, 500))
        return proxy(urlObj, reqInit, originalUrl, originalReq, ctx, retries - 1, mirrorIndex)
    }

    // 只缓存完整 200 与 4xx：206 partial 无法写入 Cache API
    let cacheTtl = 0
    if (reqInit.method === 'GET') {
        if (status === 200) {
            cacheTtl = getCacheTtl(originalUrl)
        } else if (status === 404) {
            cacheTtl = CACHE_TTL.CLIENT_ERROR
        }
    }

    if (resHdrNew.has('location')) {
        let _location = resHdrNew.get('location')
        if (_location.startsWith('//')) _location = 'https:' + _location
        else if (_location.startsWith('/')) {
            try { _location = new URL(originalUrl).origin + _location } catch (e) { }
        }
        if (checkUrl(_location))
            resHdrNew.set('location', PREFIX + _location)
        else {
            // 重定向时重新构造 reqInit，避免 body stream 已被消费导致报错
            const redirectUrl = newUrl(_location)
            if (!redirectUrl) {
                return new Response("invalid redirect location", { status: 502 })
            }
            // 同站重定向（如 /owner/repo.git → /owner/repo）必须交给浏览器跳：
            // 在 worker 里跟随会让地址栏停在旧 URL，GitHub 前端按旧路径不断重渲染 → 无限循环
            if (redirectUrl.host === urlObj.host) {
                resHdrNew.set('location', PREFIX + _location)
                resHdrNew.delete('transfer-encoding')
                resHdrNew.delete('content-encoding')
                resHdrNew.set('content-length', '0')
                return new Response(null, { status, headers: resHdrNew })
            }
            const redirectInit = {
                method: reqInit.method,
                headers: reqInit.headers,
                redirect: 'follow',
                body: null
            }
            // 缓存键沿用客户端原始 URL，否则重定向到对象存储后缓存永不命中
            return proxy(redirectUrl, redirectInit, originalUrl, originalReq, ctx, retries, mirrorIndex)
        }
    }
    resHdrNew.set('access-control-expose-headers', '*')
    resHdrNew.set('access-control-allow-origin', '*')

    resHdrNew.delete('content-security-policy')
    resHdrNew.delete('content-security-policy-report-only')
    resHdrNew.delete('clear-site-data')

    // 可缓存时先完整读取，再分别交给缓存和客户端，避免 tee 分流互相拖慢
    if (cacheTtl > 0) {
        const len = parseInt(resHdrNew.get('content-length') || '-1', 10)
        if (len >= 0 && len <= CACHE_MAX_BODY) {
            const body = await res.arrayBuffer()
            cachePut(ctx, originalUrl, new Response(body, {
                status,
                statusText: res.statusText,
                headers: resHdrNew,
            }), cacheTtl)
            return new Response(body, {
                status,
                statusText: res.statusText,
                headers: resHdrNew,
            })
        }
    }

    return new Response(res.body, {
        status,
        headers: resHdrNew,
    })
}