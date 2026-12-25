function submitAction(action) {
    const e = window.event || event;

    if (e) {
        e.preventDefault(); 
        e.stopPropagation();
    }

    document.getElementById('sbtn').value = action;
    document.getElementById('frm').requestSubmit();

    return false;
}

function setEditKey(keyName, index) {
    if (index != null) {
        document.getElementsByName("EditKey")[0].value = keyName + ";" + index;
    }
    else {
        document.getElementsByName("EditKey")[0].value = keyName;
    }
}

function setUploadFile(fileName, hidName) {
    document.getElementsByName(hidName)[0].value = fileName.replace("C:\\fakepath\\", "");
}

function sortGridColumn(keyName, columnName) {
    setEditKey(keyName, columnName);

    return submitAction('SortGridColumn');
}

var oldTr = null;

function selectGridRow(keyName, index, tr) {

    setEditKey(keyName, index);

    if (oldTr != null) {
        for (var i = 1, row; row = oldTr.parentNode.rows[i]; i++) {
            row.className = "gridUnselectedRow";
        }
    }

    if (tr != null) {
        oldTr = tr;

        tr.className = "gridSelectedRow";
    }
}

function selectTreeViewNode(keyName, index, tr) {

    setEditKey(keyName, index);

    if (oldTr != null) {
        oldTr.className = "gridUnselectedRow";
    }

    if (tr != null) {
        oldTr = tr;

        tr.className = "gridSelectedRow";
    }
}

function checkedChanged(chk, hid) {
    if (chk.checked) {
        document.getElementsByName(hid)[0].value = "true";
    }
    else {
        document.getElementsByName(hid)[0].value = "false";
    }
}

function calendarChanged(cal, type, hid) {

    var oldVal = document.getElementsByName(hid)[0].value;
    var newVal = "";

    if (oldVal == "") {
        oldVal = "1970-01-01";
    }

    var parts = oldVal.split('-');

    if (type == "year") {
        newVal = cal.value + "-" + parts[1] + "-" + parts[2];
    }
    else if (type == "month") {
        newVal = parts[0] + "-" + cal.value + "-" + parts[2];
    }
    else {
        newVal = parts[0] + "-" + parts[1] + "-" + cal.value;
    }

    document.getElementsByName(hid)[0].value = newVal;
}

function timeChanged(tm, type, hid) {

    var oldVal = document.getElementsByName(hid)[0].value;
    var newVal = "";

    var parts = oldVal.split(':');

    if (type == "hour") {
        newVal = tm.value + ":" + parts[1];
    }
    else {
        newVal = parts[0] + ":" + tm.value;
    }

    document.getElementsByName(hid)[0].value = newVal;
}

function phoneChanged(hid) {

    var countryCode = document.getElementsByName(hid + '_code')[0].value;
    var number = document.getElementsByName(hid + '_num')[0].value;

    document.getElementsByName(hid)[0].value = countryCode + number;
}

function languageChanged(lang) {
    return submitAction('EditLanguage');
}

function themeChanged(theme) {
    return submitAction('EditTheme');
}

function eventClick(keyName) {
    setEditKey(keyName, null);
    return submitAction('EventClick');
}

function eventChange(keyName) {
    setEditKey(keyName, null);

    return submitAction('EventChange');
}

function menuClick(keyName, action, isGrid) {

    if (!isGrid)
        setEditKey(keyName, null);

    document.getElementsByName("MenuAction")[0].value = action;

    return submitAction('MenuClick');
}

function showTools() {
    var style = document.getElementById('tdTools').style;
    if (style.display == "block")
        style.display = "none";
    else
        style.display = "block";
}

function onMenu(e, keyName, items, isGrid) {
    if (items === "")
        return;

    e.preventDefault();

    var menuItems = items.split(';');
    
    let menu = document.createElement("div");
    menu.id = "ctxmenu";
    menu.style = `position: absolute; top:${e.clientY - 10}px; left:${e.clientX - 40}px; background-color: white; border: 1px solid #ccc; padding: 5px;z-index: 1000;`;

    // Remove the menu on mouse leave
    menu.onmouseleave = () => menu.outerHTML = '';

    var html = "";

    menuItems.forEach(element => {
        var textAndAction = element.split(',');

        if (textAndAction[0] != "-") {
            // Create a paragraph element for each menu item
            let p = document.createElement("p");
            p.innerText = textAndAction[0];
            p.style = "margin: 0; padding: 5px; cursor: pointer;";

            // Add click event
            p.onclick = () => menuClick(keyName, textAndAction[1], isGrid);

            // Highlight on hover
            p.onmouseenter = () => p.style.backgroundColor = "#e0e0e0";
            p.onmouseleave = () => p.style.backgroundColor = "";

            menu.appendChild(p);
        }
        else
        {
            let hr = document.createElement("hr");
            
            menu.appendChild(hr);
        }
    });

    document.body.appendChild(menu);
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

var isPreventSaveOnEnter = false;

window.onscroll = function ()
{
    document.getElementById('Scroll').value = window.scrollX + ";" + window.scrollY;
}