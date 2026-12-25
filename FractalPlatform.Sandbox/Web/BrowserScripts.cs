namespace FractalPlatform.Sandbox.Web
{
    /// <summary>
    /// Scripts which read a page. They are executed in the browser and return JSON.
    /// </summary>
    public static class BrowserScripts
    {
        /// <summary>
        /// Functions which are used by other scripts.
        /// </summary>
        public const string LIBRARY = """
            const INTERACTIVE = 'a[href], button, input:not([type=hidden]), select, textarea, summary, [onclick], [ondblclick], [oncontextmenu], [role=button], [contenteditable=true]';

            const clean = text => (text || '').replace(/\s+/g, ' ').trim();

            const cut = text => text.length > 100 ? text.substring(0, 100) + '...' : text;

            const isVisible = e => {
                const rect = e.getBoundingClientRect();

                return rect.width > 0 && rect.height > 0 && e.checkVisibility({ opacityProperty: true, visibilityProperty: true });
            };

            const isUnique = selector => document.querySelectorAll(selector).length === 1;

            const getSelector = e => {
                const parts = [];

                for (let node = e; node && node !== document.documentElement; node = node.parentElement) {
                    const tag = node.localName;

                    if (node.id && isUnique('#' + CSS.escape(node.id))) {
                        parts.unshift('#' + CSS.escape(node.id));

                        break;
                    }

                    if (node === e && node.getAttribute('name')) {
                        let selector = `${tag}[name=${JSON.stringify(node.getAttribute('name'))}]`;

                        if (!isUnique(selector) && node.getAttribute('value')) {
                            selector += `[value=${JSON.stringify(node.getAttribute('value'))}]`;
                        }

                        if (isUnique(selector)) {
                            return selector;
                        }
                    }

                    const same = [...(node.parentElement?.children ?? [])].filter(x => x.localName === tag);

                    parts.unshift(same.length > 1 ? `${tag}:nth-of-type(${same.indexOf(node) + 1})` : tag);

                    if (isUnique(parts.join(' > '))) {
                        break; //a shorter selector is easier to read
                    }
                }

                return parts.join(' > ');
            };

            //text of the element itself, without elements inside
            const getOwnText = e => clean([...e.childNodes].filter(x => x.nodeType === Node.TEXT_NODE).map(x => x.data).join(' '));

            const getCaption = e => {
                const isButton = e.localName === 'input' && ['button', 'submit', 'reset'].includes(e.type);

                const isField = ['input', 'select', 'textarea'].includes(e.localName) && !isButton;

                const label = isField ? clean(e.labels?.[0]?.innerText) || e.placeholder : '';

                return clean((isButton ? e.value : isField ? label : e.innerText) || e.ariaLabel || e.title || e.alt || e.querySelector?.('img')?.alt);
            };

            const getRect = e => {
                const rect = e.getBoundingClientRect();

                return [rect.left + scrollX, rect.top + scrollY, rect.width, rect.height].map(Math.round);
            };

            //the first line of the element, the center of a link on two lines can be outside of it
            const getCenter = e => {
                const rect = [...e.getClientRects()].find(x => x.width > 0 && x.height > 0) ?? e.getBoundingClientRect();

                return { x: rect.left + rect.width / 2, y: rect.top + rect.height / 2 };
            };

            //returns null when the element gets a click in its center
            const getCover = e => {
                e.scrollIntoView({ block: 'center', inline: 'nearest', behavior: 'instant' });

                const center = getCenter(e);

                const hit = document.elementFromPoint(center.x, center.y);

                if (!hit) {
                    return 'the edge of the screen';
                }

                return e.contains(hit) || hit.contains(e) || hit.closest('label')?.control === e ? null : getSelector(hit);
            };
            """;

        /// <summary>
        /// Parameters: selector, text. Scrolls to the element, returns its center or an error.
        /// </summary>
        public const string FIND = """
            const describe = items => items.slice(0, 5).map(x => `${getSelector(x)} '${cut(getCaption(x))}'`).join(', ');

            let items;

            if (args.selector) {
                try {
                    items = [...document.querySelectorAll(args.selector)];
                } catch {
                    return { error: `'${args.selector}' is not a CSS selector.` };
                }
            } else {
                const text = clean(args.text).toLowerCase();

                const all = [...document.querySelectorAll('body *')].filter(isVisible);

                const interactive = all.filter(x => x.matches(INTERACTIVE));

                const searches = [
                    () => interactive.filter(x => getCaption(x).toLowerCase() === text),
                    () => all.filter(x => getOwnText(x).toLowerCase() === text),
                    () => interactive.filter(x => getCaption(x).toLowerCase().includes(text))
                ];

                items = searches.reduce((result, search) => result.length > 0 ? result : search(), []);

                //a button inside of a clickable card is the more exact one
                items = items.filter(x => !items.some(y => y !== x && x.contains(y)));
            }

            const name = args.selector ? `selector ${args.selector}` : `text '${args.text}'`;

            if (items.length === 0) {
                return { error: `Element with ${name} is not found. GET /browser/layout returns selectors of the page.` };
            }

            if (items.length > 1) {
                return { error: `${items.length} elements have ${name}: ${describe(items)}. Use a selector of one element.` };
            }

            const item = items[0];

            if (!isVisible(item)) {
                return { error: `Element with ${name} is not visible.` };
            }

            if (item.disabled) {
                return { error: `Element with ${name} is disabled.` };
            }

            const cover = getCover(item);

            if (cover) {
                return { error: `Element with ${name} can not be clicked by a user, it is covered by ${cover}.` };
            }

            return { ...getCenter(item), selector: getSelector(item), tag: item.localName, type: item.type ?? null, isReadOnly: item.readOnly === true, isEditable: item.isContentEditable };
            """;

        /// <summary>
        /// Parameters: selector, value. Sets a value which is chosen in a popup of the browser, not typed.
        /// </summary>
        public const string SET_VALUE = """
            const item = document.querySelector(args.selector);

            let value = args.value;

            if (item.localName === 'select') {
                const option = [...item.options].find(x => x.value === value) ?? [...item.options].find(x => clean(x.text) === clean(value));

                if (!option) {
                    return { error: `'${value}' is not in the list. Items: ${[...item.options].map(x => clean(x.text)).join(', ')}.` };
                }

                if (option.disabled) {
                    return { error: `Item '${value}' is disabled.` };
                }

                value = option.value;
            }

            const previous = item.value;

            item.focus();

            item.value = value;

            if (item.value !== value) {
                item.value = previous;

                return { error: `'${value}' is a wrong value for the type ${item.type}. A date is 2026-01-31, time is 18:30.` };
            }

            if (previous !== value) {
                item.dispatchEvent(new Event('input', { bubbles: true }));

                item.dispatchEvent(new Event('change', { bubbles: true }));
            }

            return {};
            """;

        /// <summary>
        /// Parameters: selector. Selects the old text, so the typed one replaces it.
        /// </summary>
        public const string SELECT_TEXT = """
            const item = document.querySelector(args.selector);

            item.focus();

            if (item.select) {
                item.select();
            } else {
                getSelection().selectAllChildren(item);
            }

            return {};
            """;

        /// <summary>
        /// Parameters: width, height, isTextsIncluded, isMobile.
        /// </summary>
        public const string LAYOUT = """
            const MAX_ITEMS = 300;

            const page = document.scrollingElement;

            const width = document.documentElement.clientWidth;

            const all = [...document.querySelectorAll('body *')].filter(isVisible);

            const interactive = all.filter(x => x.matches(INTERACTIVE));

            const problems = [];

            const add = (type, message, item) => {
                if (problems.filter(x => x.type === type).length < 10) {
                    problems.push(item ? { type, message, selector: getSelector(item), text: cut(getCaption(item)), rect: getRect(item) } : { type, message });
                }
            };

            if (!clean(document.body.innerText) && !document.querySelector('img, svg, canvas, video')) {
                add('empty', 'The page is empty.');
            }

            if (args.isMobile && !document.querySelector('meta[name=viewport]')) {
                add('noViewport', 'The page does not have <meta name="viewport">, a phone shows it as a small copy of the desktop page.');
            }

            //wide tables and carousels which are scrolled inside of their block are not a problem
            const isClipped = e => {
                for (let node = e.parentElement; node && node !== document.body; node = node.parentElement) {
                    if (getComputedStyle(node).overflowX !== 'visible' && node.getBoundingClientRect().right + scrollX <= width + 1) {
                        return true;
                    }
                }

                return false;
            };

            const wide = all.filter(x => {
                const rect = x.getBoundingClientRect();

                return rect.left + scrollX < width - 1 && rect.right + scrollX > width + 1;
            });

            wide.filter(x => !wide.some(y => y !== x && x.contains(y)) && !isClipped(x))
                .forEach(x => add('outside', `Goes outside of the right edge of the screen, ${width}px.`, x));

            if (page.scrollWidth > width + 1) {
                add('horizontalScroll', `The page is wider than the screen: ${page.scrollWidth}px of ${width}px.`);
            }

            document.querySelectorAll('img').forEach(x => {
                if (x.complete && x.naturalWidth === 0) {
                    add('brokenImage', `Image is not loaded: ${x.getAttribute('src') || 'src is empty'}`, x);
                }
            });

            //@Name of a layout is replaced by a value, when it is still here then the name is wrong
            const token = /(^|[\s>"'(\/=])@[A-Z]\w*(\.\w+)*/;

            all.forEach(x => {
                const values = [getOwnText(x), ...['href', 'src', 'value', 'placeholder', 'title', 'alt'].map(y => x.getAttribute(y) ?? '')];

                const value = values.find(y => token.test(y));

                if (value && !['script', 'style'].includes(x.localName)) {
                    add('token', `Name is not replaced by a value: ${value.match(token)[0].trim()}`, x);
                }
            });

            all.filter(x => getOwnText(x)).forEach(x => {
                const style = getComputedStyle(x);

                const isCut = (style.overflowX === 'hidden' && x.scrollWidth > x.clientWidth + 1) || (style.overflowY === 'hidden' && x.scrollHeight > x.clientHeight + 1);

                if (isCut && x.clientWidth > 1 && style.textOverflow !== 'ellipsis' && style.webkitLineClamp === 'none') {
                    add('cutText', 'Text does not fit into its block and is cut.', x);
                }
            });

            //the check scrolls the page and its blocks, positions are returned after it
            const scrolls = [page, ...all].filter(x => x.scrollHeight > x.clientHeight || x.scrollWidth > x.clientWidth)
                                          .map(x => [x, x.scrollLeft, x.scrollTop]);

            interactive.filter(x => !x.disabled).slice(0, MAX_ITEMS).forEach(x => {
                const cover = getCover(x);

                if (cover) {
                    add('covered', `A user can not click it, it is covered by ${cover}.`, x);
                }
            });

            scrolls.forEach(([x, left, top]) => x.scrollTo({ left, top, behavior: 'instant' }));

            const result = {
                url: location.href,
                title: document.title,
                size: { width: args.width, height: args.height, pageWidth: page.scrollWidth, pageHeight: page.scrollHeight },
                problems,
                total: interactive.length,
                elements: interactive.slice(0, MAX_ITEMS).map(x => {
                    const isField = ['input', 'select', 'textarea'].includes(x.localName);

                    const item = { selector: getSelector(x), tag: x.localName, text: cut(getCaption(x)), rect: getRect(x) };

                    if (isField) {
                        item.type = x.type;

                        item.value = x.type === 'checkbox' || x.type === 'radio' ? x.checked : cut(x.value);
                    }

                    if (x.disabled || x.readOnly) {
                        item[x.disabled ? 'disabled' : 'readOnly'] = true;
                    }

                    return item;
                })
            };

            if (args.isTextsIncluded) {
                result.texts = all.filter(x => getOwnText(x) && !['script', 'style', 'option'].includes(x.localName)).slice(0, MAX_ITEMS).map(x => {
                    const style = getComputedStyle(x);

                    return { selector: getSelector(x), text: cut(getOwnText(x)), rect: getRect(x), font: `${style.fontWeight} ${style.fontSize}`, color: style.color };
                });
            }

            return result;
            """;

        /// <summary>
        /// Parameters: selector. Returns a rectangle of the element on the page.
        /// </summary>
        public const string AREA = """
            let item;

            try {
                item = document.querySelector(args.selector);
            } catch {
                return { error: `'${args.selector}' is not a CSS selector.` };
            }

            if (!item || !isVisible(item)) {
                return { error: `Element ${args.selector} is not found or not visible.` };
            }

            const rect = item.getBoundingClientRect();

            return { x: rect.left + scrollX, y: rect.top + scrollY, width: rect.width, height: rect.height };
            """;

        public const string BLUR = "document.activeElement?.blur(); return {};";

        /// <summary>
        /// Waits until the page is drawn. A timer is for a page which is not drawn by the browser.
        /// </summary>
        public const string WAIT_FRAME = """
            return new Promise(resolve => {
                requestAnimationFrame(() => requestAnimationFrame(() => resolve({})));

                setTimeout(() => resolve({}), 500);
            });
            """;

        public const string TIMINGS = """
            //the browser adds this record a bit later than the page is loaded
            for (let i = 0; i < 25 && !performance.getEntriesByName('first-contentful-paint').length; i++) {
                await new Promise(resolve => setTimeout(resolve, 20));
            }

            const navigation = performance.getEntriesByType('navigation')[0];

            const paint = performance.getEntriesByName('first-contentful-paint')[0];

            const round = x => x ? Math.round(x * 10) / 10 : null;

            return {
                url: location.href,
                serverMs: round(navigation.responseStart - navigation.requestStart),
                firstPaintMs: round(paint?.startTime),
                domReadyMs: round(navigation.domContentLoadedEventEnd),
                loadMs: round(navigation.loadEventEnd),
                htmlBytes: navigation.decodedBodySize,
                elements: document.getElementsByTagName('*').length
            };
            """;
    }
}
