//Scripts of the standard interface and functions for own layouts of applications.
//The thick client writes many pages in one window, so global names should allow to declare them again.

function getField(name) {
    return document.getElementsByName(name)[0];
}

function submitAction(action) {
    const e = window.event;

    if (e) {
        e.preventDefault();
        e.stopPropagation();
    }

    document.getElementById('sbtn').value = action;
    document.getElementById('frm').requestSubmit();

    return false;
}

function setEditKey(keyName, index) {
    getField('EditKey').value = index != null ? keyName + ';' + index : keyName;
}

function eventClick(keyName) {
    setEditKey(keyName);

    return submitAction('EventClick');
}

function eventChange(keyName) {
    setEditKey(keyName);

    return submitAction('EventChange');
}

function updateForm() {
    return submitAction('Update');
}

function saveForm() {
    return submitAction('Save');
}

function cancelForm() {
    return submitAction('Cancel');
}

function languageChanged() {
    return submitAction('EditLanguage');
}

function themeChanged() {
    return submitAction('EditTheme');
}

var isPreventSaveOnEnter = false;

//#region Controls

function setUploadFile(fileName, hidName) {
    getField(hidName).value = fileName.replace('C:\\fakepath\\', '');
}

function checkedChanged(chk, hid) {
    getField(hid).value = chk.checked;
}

function phoneChanged(hid) {
    var number = getField(hid + '_num');

    number.value = number.value.replace(/\D/g, '');

    getField(hid).value = getField(hid + '_code').value + number.value;
}

//The component is saved as json: { Root: ... }
function changeComponent(name, change) {
    var field = getField(name);

    var json = JSON.parse(field.value);

    change(json.Root);

    field.value = JSON.stringify(json);
}

function radioChanged(name, checkedKey) {
    changeComponent(name, function (root) {
        Object.keys(root).forEach(function (key) { root[key] = key === checkedKey; });
    });
}

function likeClick(name, userName) {
    changeComponent(name, function (root) {
        var index = root.indexOf(userName);

        if (index >= 0) {
            root.splice(index, 1);
        }
        else {
            root.push(userName);
        }
    });

    return updateForm();
}

function addTag(e, name) {
    if (e.key !== 'Enter' && e.key !== ',') {
        return;
    }

    e.preventDefault();

    var input = e.target;

    var allowedItems = input.list && Array.from(input.list.options, function (x) { return x.value; });

    changeComponent(name, function (root) {
        input.value.split(',').forEach(function (value) {
            var text = value.trim().replace(/\s+/g, ' ');

            if (text && !root.includes(text) && (!allowedItems || allowedItems.includes(text))) {
                root.push(text);

                var tag = input.parentNode.querySelector('template').content.firstElementChild.cloneNode(true);

                tag.prepend(text);

                input.before(tag);
            }
        });
    });

    input.value = '';
}

function removeTag(button, name) {
    var tag = button.parentNode;

    changeComponent(name, function (root) {
        root.splice(root.indexOf(tag.firstChild.data), 1);
    });

    tag.remove();
}

//#endregion

//#region Grid and tree

function sortGridColumn(keyName, columnName) {
    setEditKey(keyName, columnName);

    return submitAction('SortGridColumn');
}

function selectGridRow(keyName, index, row) {
    setEditKey(keyName, index);

    document.querySelectorAll('.gridSelectedRow').forEach(function (x) { x.classList.remove('gridSelectedRow'); });

    if (row) {
        row.classList.add('gridSelectedRow');
    }
}

//The new node is added to the selected one
function addTreeNode(keyName) {
    if (!getField('EditKey').value.startsWith(keyName + ';')) {
        setEditKey(keyName);
    }

    return submitAction('Add');
}

//Rows do not have own handlers, the name and the url of the row are in attributes of the grid
(function () {
    var CONTROLS = 'a, button, input, select, textarea, label';

    function getRow(target) {
        var element = target.closest('.gridTable[data-name] > tbody > tr, .fp-tree [data-index]');

        if (!element) {
            return null;
        }

        var grid = element.closest('[data-name]');

        return {
            element: element,
            name: grid.dataset.name,
            index: element.dataset.index || element.sectionRowIndex,
            url: grid.dataset.url
        };
    }

    window.selectRowOfEvent = function (e) {
        var row = getRow(e.target);

        if (row) {
            selectGridRow(row.name, row.index, row.element);
        }
    };

    document.addEventListener('click', function (e) {
        var row = getRow(e.target);

        if (!row) {
            return;
        }

        var isSelected = row.element.classList.contains('gridSelectedRow');

        selectGridRow(row.name, row.index, row.element);

        if (row.element.closest('summary')) { //the node is folded only by its marker
            e.preventDefault();
        }

        if (isSelected && e.pointerType === 'touch') { //there is no double click
            openRow(e, row);
        }
    });

    document.addEventListener('dblclick', function (e) {
        var row = getRow(e.target);

        if (row) {
            openRow(e, row);
        }
    });

    function openRow(e, row) {
        if (row.url && !e.target.closest(CONTROLS)) { //fast clicks on the control should only change its value
            var url = row.url + '&index=' + row.index;

            if (!postRow(url)) {
                location.href = url;
            }
        }
    }

    //#region Changed values

    //The link of the row does not send values of the form, so changed values are posted together with the row.
    var states = new WeakMap(); //values of the form before changes of the user

    var serviceFields = ['EditKey', 'MenuAction', 'Scroll', 'sbtn', 'docID', 'parentKey', 'windowId'];

    function getState(form) {
        var values = [];

        new FormData(form).forEach(function (value, name) {
            if (!serviceFields.includes(name)) {
                values.push([name, typeof value === 'string' ? value : value.name]);
            }
        });

        return JSON.stringify(values);
    }

    function rememberState() {
        var form = document.getElementById('frm');

        if (form && !states.has(form)) {
            states.set(form, getState(form));
        }
    }

    //Own layouts and renders of applications can have links and scripts in each row
    function getRowUrl(target, attrName) {
        for (var element = target; element instanceof Element; element = element.parentElement) {
            if (attrName === 'onclick' && element.hasAttribute('href')) {
                return element.getAttribute('target') === '_blank' ? null : element.href;
            }

            var script = element.getAttribute(attrName);

            if (script) {
                var match = /^\s*location\.href='([^']+)';?\s*$/.exec(script);

                if (match) {
                    return match[1];
                }

                if (script.indexOf('stopPropagation') >= 0) { //the control in the row has own actions
                    return null;
                }
            }
        }

        return null;
    }

    //Returns false if there is nothing to save, then the row can be opened by the usual link
    function postRow(href) {
        var form = document.getElementById('frm');

        if (!form ||
            !states.has(form) ||
            !document.getElementById('sbtn') ||
            !getField('EditKey')) {
            return false;
        }

        var url;

        try {
            url = new URL(href, location.href);
        }
        catch (ex) {
            return false;
        }

        if (url.origin !== location.origin ||
            url.searchParams.get('ns') !== '0' ||
            !url.searchParams.get('click') ||
            !url.searchParams.get('index') ||
            getState(form) === states.get(form)) {
            return false;
        }

        setEditKey(url.searchParams.get('click'), url.searchParams.get('index'));

        document.getElementById('sbtn').value = 'EditRow';

        form.requestSubmit();

        return true;
    }

    function handleRowUrl(e, attrName) {
        if (e.button !== 0 ||
            e.ctrlKey || e.shiftKey || e.metaKey) { //new tab or window
            return;
        }

        var url = getRowUrl(e.target, attrName);

        if (url && postRow(url)) {
            e.preventDefault();
            e.stopImmediatePropagation();
        }
    }

    //any change of the user starts from these events
    ['pointerdown', 'mousedown', 'keydown', 'focusin'].forEach(function (name) {
        document.addEventListener(name, rememberState, true);
    });

    document.addEventListener('click', function (e) { handleRowUrl(e, 'onclick'); }, true);
    document.addEventListener('dblclick', function (e) { handleRowUrl(e, 'ondblclick'); }, true);

    //#endregion
})();

//#endregion

//#region Menu

function menuClick(keyName, action, isGrid) {
    if (!isGrid) { //the row is already selected
        setEditKey(keyName);
    }

    getField('MenuAction').value = action;

    return submitAction('MenuClick');
}

(function () {
    var LONG_PRESS_IN_MS = 600;

    var menu = null;

    var touch = null;

    function close() {
        if (menu) {
            menu.remove();

            menu = null;
        }
    }

    //Items have the format: "Text,Action;-;Text,Action"
    window.onMenu = function (e, keyName, items, isGrid) {
        if (items === '') {
            return;
        }

        e.preventDefault();

        close();

        if (isGrid) {
            selectRowOfEvent(e);
        }

        menu = document.createElement('div');

        menu.id = 'ctxmenu';
        menu.className = 'fp-popup';
        menu.setAttribute('role', 'menu');

        items.split(';').forEach(function (item) {
            var parts = item.split(',');

            if (parts[0] === '-') {
                menu.append(document.createElement('hr'));

                return;
            }

            var button = document.createElement('button');

            button.type = 'button';
            button.textContent = parts[0];
            button.setAttribute('role', 'menuitem');
            button.onclick = function () {
                close();

                menuClick(keyName, parts[1], isGrid);
            };

            menu.append(button);
        });

        document.body.append(menu);

        var root = document.documentElement;

        menu.style.left = Math.max(0, Math.min(e.clientX, root.clientWidth - menu.offsetWidth)) + 'px';
        menu.style.top = Math.max(0, Math.min(e.clientY, window.innerHeight - menu.offsetHeight)) + 'px';

        menu.querySelector('button')?.focus({ preventScroll: true });
    };

    document.addEventListener('pointerdown', function (e) {
        if (menu && !menu.contains(e.target)) {
            close();
        }
    }, true);

    document.addEventListener('keydown', function (e) {
        if (!menu) {
            return;
        }

        if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
            var buttons = Array.from(menu.querySelectorAll('button'));

            var index = buttons.indexOf(document.activeElement) + (e.key === 'ArrowDown' ? 1 : -1);

            buttons.at(index % buttons.length).focus();
        }
        else if (e.key === 'Escape' || e.key === 'Tab') {
            close();
        }
        else {
            return;
        }

        e.preventDefault();
    }, true);

    window.addEventListener('resize', close);

    window.addEventListener('scroll', function (e) {
        if (menu && !menu.contains(e.target)) {
            close();
        }
    }, true);

    //Some mobile browsers do not have the contextmenu event, so the menu is opened by the long press
    function cancelPress() {
        if (touch) {
            clearTimeout(touch.timer);
        }
    }

    document.addEventListener('touchstart', function (e) {
        cancelPress();

        touch = null;

        var point = e.touches[0];

        if (e.touches.length === 1 && e.target.closest('[oncontextmenu]')) {
            touch = {
                isOpened: false,
                timer: setTimeout(function () {
                    touch.isOpened = true;

                    e.target.dispatchEvent(new MouseEvent('contextmenu', {
                        bubbles: true,
                        cancelable: true,
                        clientX: point.clientX,
                        clientY: point.clientY
                    }));
                }, LONG_PRESS_IN_MS)
            };
        }
    }, { capture: true, passive: true });

    ['touchmove', 'touchcancel', 'contextmenu'].forEach(function (name) {
        document.addEventListener(name, cancelPress, { capture: true, passive: true });
    });

    document.addEventListener('touchend', function (e) {
        cancelPress();

        if (touch && touch.isOpened) { //it is not a click on the row
            e.preventDefault();
        }
    }, { capture: true, passive: false });
})();

//#endregion

window.onscroll = function () {
    var scroll = document.getElementById('Scroll');

    if (scroll) { //own layouts do not have to contain this field
        scroll.value = window.scrollX + ';' + window.scrollY;
    }
};

//Long lists have only the current item on the page, it is marked by data-search.
//The search is opened instead of the usual list, items are requested by parts from the control, see GetControlData.
(function () {
    var MARKER = 'option[data-search]';

    var DELAY_IN_MS = 250;

    var popup = null; //opened list

    var touch = null;

    function getSelect(target) {
        var select = target instanceof Element ? target.closest('select') : null;

        return select && !select.disabled && select.form && select.querySelector(MARKER) ? select : null;
    }

    function getUrl(select, text, skip) {
        var url = new URL(select.form.getAttribute('action') || '', location.href);

        //  /App/Form => /App/GetControlData
        url.pathname = url.pathname.replace(/([^/]+)\/?$/, 'GetControlData');
        url.search = '';

        var windowId = select.form.elements['windowId'];

        if (windowId) {
            url.searchParams.set('wid', windowId.value);
        }

        url.searchParams.set('control', select.name);
        url.searchParams.set('text', text);
        url.searchParams.set('skip', skip);

        return url.href;
    }

    function close(isFocus) {
        if (popup) {
            var current = popup;

            popup = null;

            clearTimeout(current.timer);

            current.element.remove();

            if (isFocus) {
                current.select.focus();
            }
        }
    }

    function choose(row) {
        var select = popup.select;

        var option = row.option;

        close(true);

        if (!option) {
            option = select.querySelector(MARKER);

            if (option.selected && option.value === row.value) {
                return;
            }

            option.value = row.value;
            option.text = row.textContent;
        }
        else if (option.selected) {
            return;
        }

        option.selected = true;

        select.dispatchEvent(new Event('input', { bubbles: true }));
        select.dispatchEvent(new Event('change', { bubbles: true }));
    }

    function setActive(row) {
        if (popup.active) {
            popup.active.setAttribute('aria-selected', 'false');
        }

        popup.active = row;

        if (row) {
            row.setAttribute('aria-selected', 'true');
        }
    }

    function addRow(value, text, option) {
        var row = document.createElement('div');

        row.setAttribute('role', 'option');
        row.textContent = text;
        row.title = text;
        row.value = value;
        row.option = option;
        row.onmousemove = function () { setActive(row); };
        row.onclick = function () { choose(row); };

        popup.list.appendChild(row);

        if (!popup.active || (popup.skip === 0 && popup.select.value === value)) {
            setActive(row);
        }
    }

    function setMessage(text) {
        popup.message.textContent = text;
        popup.message.hidden = !text;
    }

    function load(isNew) {
        var current = popup;

        if (isNew) {
            current.skip = 0;
        }

        var text = current.input.value.trim();

        var request = ++current.request; //answers of previous requests are ignored

        current.isLoading = true;

        fetch(getUrl(current.select, text, current.skip), {
            credentials: 'same-origin'
        }).then(function (response) {
            if (!response.ok) {
                throw new Error(response.status === 409 || response.status === 404
                    ? 'This form is not available any more. Reload the page.'
                    : response.status + ' ' + response.statusText);
            }

            return response.json();
        }).then(function (result) {
            if (popup !== current || current.request !== request) {
                return;
            }

            if (isNew) {
                current.list.textContent = '';
                current.list.scrollTop = 0;

                setActive(null);

                if (text === '') { //usual items of the page, for example the empty one
                    Array.from(current.select.options).forEach(function (option) {
                        if (!option.matches(MARKER)) {
                            addRow(option.value, option.text, option);
                        }
                    });
                }
            }

            result.items.forEach(function (item) {
                addRow(item[0], item[1]);
            });

            if (isNew && current.active) {
                current.active.scrollIntoView({ block: 'nearest' });
            }

            setMessage(current.list.firstChild ? '' : 'Nothing found');

            if (isNew) {
                current.element.scrollIntoView({ block: 'nearest' }); //the select can be at the bottom of the window
            }

            current.skip += result.items.length;
            current.hasMore = result.hasMore;
            current.isLoading = false;

            loadNext();
        }).catch(function (ex) {
            if (popup === current && current.request === request) {
                setMessage(ex.message);

                current.hasMore = false;
                current.isLoading = false;
            }
        });
    }

    function loadNext() {
        var list = popup.list;

        if (popup.hasMore &&
            !popup.isLoading &&
            list.scrollTop + list.clientHeight >= list.scrollHeight - 100) {
            load(false);
        }
    }

    function onInput() {
        clearTimeout(popup.timer);

        popup.request++; //items of the previous text are not needed
        popup.isLoading = true;

        popup.timer = setTimeout(function () { load(true); }, DELAY_IN_MS);
    }

    function onKeyDown(e) {
        if (e.isComposing) {
            return;
        }

        if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
            var row = popup.active && (e.key === 'ArrowDown' ? popup.active.nextSibling : popup.active.previousSibling);

            if (row) {
                setActive(row);

                row.scrollIntoView({ block: 'nearest' });
            }
        }
        else if (e.key === 'Enter') {
            if (popup.active && !popup.isLoading) { //the list can show items of the previous text
                choose(popup.active);
            }
        }
        else if (e.key === 'Escape' || e.key === 'Tab') {
            close(true);
        }
        else {
            return;
        }

        e.preventDefault();
        e.stopPropagation();
    }

    function open(select, text) {
        close(false);

        var rect = select.getBoundingClientRect();

        var width = Math.min(Math.max(rect.width, 250), document.documentElement.clientWidth);

        var left = Math.max(0, Math.min(rect.left, document.documentElement.clientWidth - width));

        var element = document.createElement('div');

        element.className = 'fp-popup';
        element.style.position = 'absolute'; //it is scrolled together with the select
        element.style.width = width + 'px';

        var input = document.createElement('input');

        input.type = 'text';
        input.autocomplete = 'off';
        input.placeholder = 'Search...';
        input.setAttribute('aria-label', 'Search');
        input.value = text;
        input.oninput = onInput;

        var list = document.createElement('div');

        list.setAttribute('role', 'listbox');
        list.onscroll = loadNext;

        var message = document.createElement('p');

        element.append(input, list, message);
        element.onkeydown = onKeyDown;

        popup = { select: select, element: element, input: input, list: list, message: message, active: null, request: 0, skip: 0 };

        document.body.appendChild(element);

        //parents of the element can be positioned, so the place is corrected by the real one
        element.style.left = '0';
        element.style.top = '0';

        var origin = element.getBoundingClientRect();

        element.style.left = (left - origin.left) + 'px';
        element.style.top = (rect.bottom - origin.top) + 'px';

        setMessage('Loading...');

        input.focus();

        load(true);
    }

    function onPress(e) {
        if (popup && popup.element.contains(e.target)) {
            return;
        }

        var select = e.button > 0 ? null : getSelect(e.target);

        var isOpened = popup && popup.select === select;

        close(false);

        if (select) {
            e.preventDefault(); //do not open the usual list

            if (!isOpened) {
                open(select, '');
            }
        }
    }

    document.addEventListener('mousedown', onPress, true);

    //mobile browsers open the usual list after the touch
    document.addEventListener('touchstart', function (e) {
        touch = e.touches.length === 1 ? { x: e.touches[0].clientX, y: e.touches[0].clientY } : null;
    }, { capture: true, passive: true });

    document.addEventListener('touchend', function (e) {
        var point = e.changedTouches[0];

        if (touch &&
            e.cancelable &&
            Math.abs(point.clientX - touch.x) < 10 &&
            Math.abs(point.clientY - touch.y) < 10 &&
            getSelect(e.target)) {
            onPress(e);
        }

        touch = null;
    }, { capture: true, passive: false });

    document.addEventListener('keydown', function (e) {
        var select = getSelect(e.target);

        if (!select || e.ctrlKey || e.metaKey) {
            return;
        }

        var isText = e.key.length === 1 && e.key !== ' ' && !e.altKey;

        if (isText || [' ', 'Enter', 'F4', 'ArrowDown', 'ArrowUp', 'PageDown', 'PageUp', 'Home', 'End'].includes(e.key)) {
            e.preventDefault();

            open(select, isText ? e.key : '');
        }
    }, true);
})();
