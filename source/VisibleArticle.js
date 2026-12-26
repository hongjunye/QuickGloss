// Executed only when the reader requests an import. Build a new, inert
// document from visible text, figure legends and layout tags. Never serialize the live DOM.
(printOnly => {
    // Track only this import's visible illustrations. Polling must not
    // walk the article or repeatedly replace image sources during layout.
    const marked = "img[data-quickgloss-pending]";
    if (printOnly==="restore") {
        for (const img of document.querySelectorAll(marked)) img.removeAttribute("data-quickgloss-pending");
        document.querySelector("style[data-quickgloss-print]")?.remove();
        return "restored";
    }
    if (printOnly==="status") {
        const list=[...document.querySelectorAll(marked)];
        return list.some(img=>!img.complete)?"pending":list.some(img=>!img.naturalWidth)?"failed":"ready";
    }
    const shown = node => node.getClientRects().length && getComputedStyle(node).visibility !== "hidden";
    if (!document.body || [...document.querySelectorAll('input[type="password"],input[autocomplete="one-time-code"],#challenge-form')].some(shown))
        return null;
    // User-requested public caption and table disclosure. Never run this on import.
    // Match only known journal paths and the actual visible control. A
    // supplement link can only be a no-op toggle, never a download or URL.
    if (printOnly==="folded" || printOnly==="expand") {
        const host=location.host;
        const aha=host==="www.ahajournals.org";
        const journal=aha ? /^\/doi\/10\.1161\/JAHA\.\d{3}\.\d{6}\/?$/i
            : host==="rupress.org" ? /^\/jem\/article\/\d+\/\d+\/e\d+\/\d+(?:\/[^/]*)?$/
            : host==="elifesciences.org" ? /^\/articles\/\d+\/?$/ : null;
        const publicPage=()=>journal && location.protocol==="https:" && location.host===host &&
            !location.username && !location.password && journal.test(location.pathname) &&
            !document.querySelector("#challenge-form,dialog[open],[aria-modal=true]");
        if (!publicPage()) return 0;
        const rup=host==="rupress.org";
        const selector=aha
            ? "main article .core-container figure.table > .collapsible-figure-btn__wrapper > button.collapsible-figure-btn"
            : rup
            ? "[role=main] .article-body .widget-ArticleFulltext .supplemental-figure.supplemental-figure-section > a.js-supplemental-figure-toggle.supplemental-figure-toggle"
            : "main .main-content-grid .asset-viewer-inline figure.captioned-asset figcaption button.caption-text__toggle.caption-text__toggle--see-more";
        const eligible=button=>{
            if (!button.isConnected || !button.matches(selector) || button.disabled || button.form ||
                button.hasAttribute("formaction") || button.parentElement?.closest("a,button") ||
                button.closest("form,aside,nav,dialog,.visuallyhidden,[hidden],[aria-hidden=true],[contenteditable],[role=dialog]") ||
                !shown(button) || getComputedStyle(button).opacity==="0") return false;
            if (aha) {
                const figure=button.closest("figure.table");
                return figure && figure.id && button.getAttribute("aria-controls")===figure.id &&
                    button.getAttribute("aria-expanded")==="false" &&
                    !button.matches("[form],[formtarget],[data-href],[disabled],[aria-disabled=true]") &&
                    !!figure.querySelector(":scope > .collapsible-wrapper.collapsed .table-wrap table") &&
                    /^expand table$/i.test(button.innerText.trim());
            }
            if (!rup) return /^\s*see more\s*»?\s*$/i.test(button.innerText);
            const label=button.parentElement.querySelector(":scope > .fig-label.supplemental-figure-label");
            return label && shown(label) && /^Figure S\d+[a-z]?\.?$/i.test(label.innerText.trim()) &&
                button.getAttribute("href")==="javascript:;" && !button.matches("[download],[target],[ping]") &&
                /^\+\s*expand view$/i.test(button.innerText.trim());
        };
        const controls=[...document.querySelectorAll(selector)].filter(eligible);
        if (printOnly==="folded") return controls.length;
        let expanded=0;
        for (const button of controls.slice(0,60)) {
            if (!publicPage() || !eligible(button)) continue;
            button.click();
            expanded++;
        }
        return expanded;
    }
    if (printOnly===true) return "ready";
    const main = [...document.querySelectorAll('main,[role="main"]')].find(shown) || document.body;
    const articles = [...main.querySelectorAll('article')].filter(shown);
    const root = articles.sort((a,b)=>b.innerText.length-a.innerText.length)[0];
    const fullText=[...main.querySelectorAll(".article-body .widget-ArticleFulltext")].find(shown);
    const paper=main.querySelector('article section#bodymatter[property="articleBody"]')?.closest("article");
    // A journal may split its byline and abstract from the main section.
    // Restrict the expanded scope to the owning article, never the whole site.
    const owner=main.closest("article");
    const splitAbstract=owner && owner.querySelector("#article-item-abstract-container") &&
        main.querySelector("#article-item-main-sections") ? owner : null;
    const content = splitAbstract || paper || (fullText ? fullText.closest(".article-body") :
        root && root.innerText.length>main.innerText.length*.5 ? root : main);
    const inert = document.implementation.createHTMLDocument(document.title.slice(0,500));
    const skip = "script,style,link,noscript,template,form,input,textarea,button,select,iframe,embed,object,svg,canvas,video,audio,nav,aside,footer,dialog,[contenteditable],[role=navigation],[role=dialog],[role=banner]";
    // Only admit the illustration in the publisher's zoom control,
    // never the button, handlers, form, or any other button text.
    function zoomImage(img) {
        const button=img.closest("button.html-media-button");
        if(!button || button.querySelectorAll("img").length!==1 || !shown(button) ||
            button.closest("form,[hidden],[aria-hidden=true],dialog,[role=dialog]") ||
            button.parentElement?.closest(skip)) return false;
        const panel=button.closest(".html-fig-wrap,.html-table-wrap");
        const cap=panel?.querySelector(":scope > .html-fig_description,:scope > .html-table_wrap_discription,:scope > .html-table_wrap_description");
        return !!cap && shown(cap) && /^\s*(?:tab(?:le)?\.?|fig(?:ure)?\.?|图|表)\s*[A-Z]?\d+/i.test(cap.innerText);
    }
    function lazySource(img) {
        const raw=img.dataset.src || img.dataset.original || img.dataset.lazySrc || img.dataset.originalSrc;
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
    if (printOnly==="prepare" || printOnly==="preparePrint") {
        // Ask the browser to finish lazy article images in the current session.
        const eligible=[...content.querySelectorAll("img")].filter(n=>
            (!n.closest(skip+",[hidden],[aria-hidden=true]") || zoomImage(n)) && shown(n) &&
            !/(?:^|[\s./_-])(?:logos?|icon|avatar|badge|spacer|tracking-pixel)(?:[\s./_-]|$)/i.test(n.id+" "+n.className+" "+n.src));
        const scope="figure,[role=figure],.fig-section,.fig,.figure,.figure-wrap,.article-figure,.fig-container,.table-wrap,.html-fig-wrap,.html-table-wrap";
        const illustrations=eligible.filter(n=>n.closest(scope));
        const images=illustrations.concat(eligible.filter(n=>!n.closest(scope))).slice(0,80);
        for (const img of images) {
            if (img.closest(scope) || !illustrations.length) img.setAttribute("data-quickgloss-pending","");
            if (img.loading==="lazy") img.loading="eager";
            if (img.dataset.srcset && !img.srcset && img.dataset.srcset.length<=16384 &&
                img.dataset.srcset.split(",").every(entry=>{
                    try {
                        const candidate=new URL(entry.trim().split(/\s+/)[0],document.baseURI);
                        return candidate.protocol==="https:" && !candidate.username && !candidate.password;
                    } catch {return false;}
                })) img.srcset=img.dataset.srcset;
            const lazy=lazySource(img);
            if (lazy && img.src!==lazy) img.src=lazy;
        }
        // Keep the image and the first line of its caption together without
        // preventing long legends from flowing onto the following page.
        if (printOnly==="preparePrint") {
            const style=document.createElement("style");
            style.setAttribute("data-quickgloss-print","");
            style.textContent="@media print {"+
                "figure:has("+marked+"){overflow:visible!important;max-height:none!important;height:auto!important;break-inside:auto!important}"+
                marked+"{max-width:100%!important;max-height:6.85in!important;width:auto!important;height:auto!important;object-fit:contain!important;break-inside:avoid!important;break-after:avoid!important}"+
                "figure a:has("+marked+"),figure picture:has("+marked+"){break-after:avoid!important;break-inside:avoid!important;max-height:none!important;height:auto!important}"+
                "figure a:has("+marked+")::after,figure a:has("+marked+")::before{content:none!important}"+
                "figure:has("+marked+") figcaption{break-before:avoid!important;break-inside:auto!important;orphans:2}"+
                "}";
            document.head?.append(style);
        }
        return images.some(n=>!n.complete)?"pending":images.some(n=>!n.naturalWidth)?"failed":"ready";
    }
    const allowed = new Set("article main section div header h1 h2 h3 h4 h5 h6 p li ul ol dl dd dt pre blockquote br figcaption figure picture img sup sub b strong i em span table thead tbody tfoot tr td th caption math semantics mrow mstyle msup msub msubsup munder mover munderover mfrac msqrt mroot mi mn mo mtext ms mspace mfenced mpadded menclose mtable mtr mlabeledtr mtd maction".split(" "));
    // A publisher can collapse a legend without removing it from the article.
    // Admit the specific caption containers only, never a whole hidden subtree.
    const isLegend = node => {
        const scope = "figure,[role=figure],.fig-section,.fig,.figure,.figure-wrap,.table-wrap,.fig-wrapper,.article-figure,.fig-container";
        const figure = node.closest(scope) || (node.previousElementSibling?.matches(scope) ? node.previousElementSibling : null);
        if (!figure) return false;
        if (node.matches("figcaption,.figcaption,.caption,.fig-caption,.fig-caption-title,.fig-caption-content,.fig-description,.fig-legend,.figure-caption,.figure-caption-content,.figure-caption-title,.figure-description,.figure-legend,[data-test=bottom-caption],.figure__caption,.figure__caption__text__content")) return true;
        if (node.matches(".accordion__content,.collapse,.caption-content") && node.closest("figcaption,.fig-caption,.figure-caption,.caption")) return true;
        if (!node.id) return false;
        return [...figure.querySelectorAll("img")].some(img =>
            ["aria-describedby","aria-labelledby"].some(attr =>
                (img.getAttribute(attr)||"").split(/\s+/).includes(node.id)));
    };
    const copiedCaptions = new WeakSet();
    let nodes = 0, length = 0, inlineLength = 0, ended = false;
    function copy(node,parent,legend=false) {
        if (ended || copiedCaptions.has(node)) return;
        if (++nodes>90000 || length>2500000) throw Error("Article too large");
        if (node.nodeType===3) {
            length+=node.data.length;
            parent.append(inert.createTextNode(node.data));
            return;
        }
        if (node.nodeType!==1) return;
        if (node.matches("button") && shown(node) && !node.matches("[hidden],[aria-hidden=true]") && !legend) {
            const illustration=node.matches(".html-media-button") && node.querySelector("img");
            if (illustration && zoomImage(illustration) && shown(illustration)) {
                copy(illustration,parent);
                return;
            }
            const box=node.parentElement;
            const cap=box?.nextElementSibling;
            if (/^(?:f|fig)\d+$/i.test(box?.id || "") && node.getAttribute("aria-haspopup")==="dialog" &&
                cap?.matches(".caption,figcaption") && shown(cap) && /^\s*fig(?:ure)?\.?\s*\d+/i.test(cap.innerText)) {
                const img=node.querySelector(":scope > img");
                if (img && shown(img)) {
                    const f=inert.createElement("figure");
                    copy(img,f);
                    if (f.querySelector("img")) {
                        const legendNode=inert.createElement("figcaption");
                        for (const child of cap.childNodes) copy(child,legendNode,true);
                        f.append(legendNode);
                        parent.append(f);
                        copiedCaptions.add(cap);
                    }
                }
            }
            for (const f of node.querySelectorAll(":scope > figure")) {
                if (f.querySelector("figcaption")) copy(f,parent);
            }
            return;
        }
        if (node.matches('object[type="image/svg+xml"][data]') && node.closest("figure") &&
            !legend && shown(node) && !node.matches("[hidden],[aria-hidden=true]") && /^https?:\/\//i.test(node.data)) {
            const image=inert.createElement("img");
            image.setAttribute("src",node.data);
            parent.append(image);
            return;
        }
        if (node.matches("#trendmd-suggestions,.trendmd-widget")) return;
        if (node.matches(skip) || node.matches("math annotation,math annotation-xml,math mphantom")) return;
        if (fullText && node.matches(".backreferences-title")) { ended=true; return; }
        const css=getComputedStyle(node);
        const folded=node.matches("[hidden],[aria-hidden=true]") || css.display==="none" ||
            (css.visibility==="hidden" && !legend) || css.opacity==="0" || css.contentVisibility==="hidden";
        if (folded && !isLegend(node)) return;
        legend=legend || folded;
        if (legend && node.matches("img,picture")) return;
        const tag=node.localName;
        const dest=inert.createElement(allowed.has(tag)?tag:"span");
        if (tag==="mfenced" || tag==="mfrac" || tag==="maction" || tag==="math") {
            const names=tag==="mfenced"?["open","close","separators"]:tag==="mfrac"?["linethickness"]:
                tag==="maction"?["selection"]:["display"];
            for (const name of names)
                if (node.hasAttribute(name)) dest.setAttribute(name,node.getAttribute(name).slice(0,32));
        }
        if (tag==="td" || tag==="th") {
            dest.setAttribute("rowspan",String(node.rowSpan));
            dest.setAttribute("colspan",String(node.colSpan));
        }
        if (tag==="img") {
            const link=node.closest("a[href]");
            const large=link && node.closest("figure,.fig,.figure,.table-wrap") &&
                (/\.(?:png|jpe?g|gif)$/i.test(link.pathname) ||
                (node.src && link.origin+link.pathname===node.src.split("?")[0] && /[?&]size=(medium|large)(&|$)/i.test(link.search))) &&
                /^https:\/\//i.test(link.href) && !link.username && !link.password ? link.href : null;
            const src=large || lazySource(node) || (node.complete && !node.naturalWidth ? node.src : node.currentSrc) || node.src;
            const inline=/^data:image\/(?:png|jpeg);base64,/i.test(src) && node.closest("figure,.figure");
            if(inline) {if(inlineLength+src.length>1500000) return;inlineLength+=src.length;}
            else if(!/^https?:\/\//i.test(src) || src.length>4096) return;
            dest.setAttribute("src",src);
            dest.setAttribute("alt",node.alt.slice(0,500));
            if(node.src && node.src!==src && /^https?:\/\//i.test(node.src) && node.src.length<=4096) {
                dest.setAttribute("data-src",src);
                dest.setAttribute("src",node.src);
            }
            if(node.naturalWidth>2) dest.setAttribute("width",node.naturalWidth);
            if(node.naturalHeight>2) dest.setAttribute("height",node.naturalHeight);
        }
        for (const name of ["class","id","data-title","data-test","aria-describedby","aria-labelledby","property","role"])
            if (node.hasAttribute(name)) dest.setAttribute(name,node.getAttribute(name).slice(0,350));
        parent.append(dest);
        for (const child of node.childNodes) copy(child,dest,legend);
    }
    for (const meta of document.querySelectorAll("meta[name]")) {
        if (!/^(keywords|citation_(title|doi|journal_title|publication_date|author|keywords)|dc\.(date|subject))$/i.test(meta.name)) continue;
        const tag=inert.createElement("meta");
        tag.name=meta.name;
        tag.content=meta.content.slice(0,500);
        inert.head.append(tag);
    }
    if (fullText || content.querySelector(".main-content-grid,#article-contents,article.main-article")) {
        const explicit=[...document.querySelectorAll("h1.content-header__title,h1.article-title")].find(heading=>
            shown(heading) && !heading.closest(skip+",[hidden],[aria-hidden=true]"));
        const heading=main.querySelector(".widget-ArticleTopInfo h1,h1.wi-article-title") || explicit ||
                      inert.head.querySelector('meta[name="citation_title"]');
        if(heading && !content.querySelector("h1") && shown(heading) && heading.matches("h1.wi-article-title")) {
            // Retain the badge's own class, so the parser can omit only
            // the access badge and preserve any genuine title words.
            copy(heading,inert.body);
        } else if(heading && !content.querySelector("h1")) {
            const title=inert.createElement("h1");
            if (heading.matches("h1.content-header__title")) title.className="content-header__title";
            title.textContent=(heading.innerText || heading.content || "").trim();
            inert.body.append(title);
        }
    }
    copy(content,inert.body);
    return inert.documentElement.outerHTML;
})
