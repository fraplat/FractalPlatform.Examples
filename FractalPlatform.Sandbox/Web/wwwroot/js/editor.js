//Editor of the Code component, it is based on the Ace library (https://ace.c9.io).
//The page loads this file only if it has this component.

var BEAUTIFY_URL = 'https://cdnjs.cloudflare.com/ajax/libs/js-beautify/1.14.0/';

function createCodeEditor(name, type, fontSize, isReadOnly, isFormat) {
    var editor = ace.edit(name);

    editor.session.setMode('ace/mode/' + type);
    editor.setTheme('ace/theme/monokai');
    editor.setFontSize(fontSize);
    editor.setReadOnly(isReadOnly);

    document.addEventListener('submit', function () {
        document.getElementById(name + 'Hidden').value = editor.getValue();
    });

    if (isFormat) {
        switch (type) {
            case 'json':
                formatJson(editor);
                break;
            case 'html':
                formatHtml(editor);
                break;
            case 'csharp':
                formatCSharp(editor);
                break;
        }
    }

    return editor;
}

//The library is loaded only for the formatting
function beautify(editor, fileName, functionName) {
    if (!editor || !editor.getValue().trim()) {
        return;
    }

    function format() {
        editor.session.setValue(window[functionName](editor.getValue(), { indent_size: 4 }));
    }

    if (window[functionName]) {
        format();

        return;
    }

    var script = document.createElement('script');

    script.src = BEAUTIFY_URL + fileName;
    script.onload = format;

    document.head.append(script);
}

function formatHtml(editor) {
    beautify(editor, 'beautify-html.min.js', 'html_beautify');
}

function formatCSharp(editor) {
    beautify(editor, 'beautify.min.js', 'js_beautify');
}

function formatJson(editor) {
    if (!editor || !editor.getValue().trim()) {
        return;
    }

    try {
        editor.session.setValue(JSON.stringify(JSON.parse(editor.getValue()), null, 4));
    }
    catch (e) {
        alert(e.message);
    }
}
