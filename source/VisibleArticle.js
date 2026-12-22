// Executed only when the reader requests an import. Build a new, inert
// document from visible text and layout tags. Never serialize the live DOM.
(printOnly => {
    const shown = node => node.getClientRects().length && getComputedStyle(node).visibility !== "hidden";
    if (!document.body || [...document.querySelectorAll('input[type="password"],input[autocomplete="one-time-code"],#challenge-form')].some(shown))
        return null;
    if (printOnly===true) return "ready";
    const main = [...document.querySelectorAll('main,[role="main"]')].find(shown) || document.body;
    const articles = [...main.querySelectorAll('article')].filter(shown);
    const root = articles.sort((a,b)=>b.innerText.length-a.innerText.length)[0];
    const fullText=[...main.querySelectorAll(".article-body .widget-ArticleFulltext")].find(shown);
    const content = fullText ? fullText.closest(".article-body") :
        root && root.innerText.length>main.innerText.length*.5 ? root : main;
    const inert = document.implementation.createHTMLDocument(document.title.slice(0,500));
    const skip = "script,style,link,noscript,template,form,input,textarea,button,select,iframe,embed,object,svg,canvas,video,audio,nav,aside,footer,dialog,[contenteditable],[hidden],[aria-hidden=true],[role=navigation],[role=dialog],[role=banner]";
    function lazySource(img) {
        const raw=img.dataset.src || img.dataset.original || img.dataset.lazySrc;
        if (!raw) return null;
        const src=img.currentSrc || img.src;
        if (src && img.naturalWidth>2 && !src.startsWith("data:") &&
            !/(?:preloader|placeholder|loading|spinner|blank)\.(?:gif|png|svg|jpg)(?:[?#]|$)/i.test(src) &&
            !img.matches(".lazy,.lazyload")) return null;
        try {
            const url=new URL(raw,document.baseURI);
            if (url.protocol==="https:" && !url.username && !url.password) return url.href;
        } catch {}
        return null;
    }
    if (printOnly==="prepare") {
        // Ask the browser to finish lazy article images in the current session.
        const images=[...content.querySelectorAll("img")].filter(n=>!n.closest(skip) && shown(n)).slice(0,40);
        for (const img of images) {
            if (img.loading==="lazy") img.loading="eager";
            const lazy=lazySource(img);
            if (lazy && img.src!==lazy) img.src=lazy;
        }
        return images.some(n=>!n.complete)?"pending":"ready";
    }
    const allowed = new Set("article main section div header h1 h2 h3 h4 h5 h6 p li ul ol dl dd dt pre blockquote br figcaption figure picture img sup sub b strong i em span table tr td th caption".split(" "));
    let nodes = 0, length = 0, ended = false;
    function copy(node,parent) {
        if (ended) return;
        if (++nodes>90000 || length>2500000) throw Error("Article too large");
        if (node.nodeType===3) {
            length+=node.data.length;
            parent.append(inert.createTextNode(node.data));
            return;
        }
        if (node.nodeType!==1 || node.matches(skip)) return;
        if (fullText && node.matches(".backreferences-title")) { ended=true; return; }
        const css=getComputedStyle(node);
        if (css.display==="none" || css.visibility==="hidden" || css.opacity==="0" || css.contentVisibility==="hidden") return;
        const tag=node.localName;
        const dest=inert.createElement(allowed.has(tag)?tag:"span");
        if (tag==="img") {
            const src=lazySource(node) || node.currentSrc || node.src;
            if(!/^https?:\/\//i.test(src) || src.length>4096) return;
            dest.setAttribute("src",src);
            dest.setAttribute("alt",node.alt.slice(0,500));
            if(node.naturalWidth>2) dest.setAttribute("width",node.naturalWidth);
            if(node.naturalHeight>2) dest.setAttribute("height",node.naturalHeight);
        }
        for (const name of ["class","id","data-title","data-test","aria-describedby"])
            if (node.hasAttribute(name)) dest.setAttribute(name,node.getAttribute(name).slice(0,350));
        parent.append(dest);
        for (const child of node.childNodes) copy(child,dest);
    }
    for (const meta of document.querySelectorAll("meta[name]")) {
        if (!/^(citation_(title|doi|journal_title|publication_date|author)|dc\.date)$/i.test(meta.name)) continue;
        const tag=inert.createElement("meta");
        tag.name=meta.name;
        tag.content=meta.content.slice(0,500);
        inert.head.append(tag);
    }
    if (fullText) {
        const heading=main.querySelector(".widget-ArticleTopInfo h1,h1.wi-article-title") ||
                      inert.head.querySelector('meta[name="citation_title"]');
        if(heading && !content.querySelector("h1")) {
            const title=inert.createElement("h1");
            title.textContent=(heading.innerText || heading.content || "").trim();
            inert.body.append(title);
        }
    }
    copy(content,inert.body);
    return inert.documentElement.outerHTML;
})
