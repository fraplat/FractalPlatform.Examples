//Upload of big files by parts, the protocol is described on https://tus.io.
//The page loads this file only if it has the control with big files.

(function () {
    var PART_SIZE = 5 * 1024 * 1024;

    var RETRY_DELAYS_IN_MS = [0, 1000, 3000, 5000];

    var HEADERS = { 'Tus-Resumable': '1.0.0' };

    function encodeMetadata(metadata) {
        return Object.keys(metadata).map(function (key) {
            var bytes = new TextEncoder().encode(metadata[key]);

            return key + ' ' + btoa(String.fromCharCode.apply(null, bytes));
        }).join(',');
    }

    //fetch does not have the progress of the upload
    function send(method, url, headers, body, onProgress) {
        return new Promise(function (resolve, reject) {
            var request = new XMLHttpRequest();

            request.open(method, url);

            Object.entries(Object.assign({}, HEADERS, headers)).forEach(function (header) {
                request.setRequestHeader(header[0], header[1]);
            });

            request.upload.onprogress = function (e) {
                if (onProgress) {
                    onProgress(e.loaded);
                }
            };

            request.onload = function () {
                if (request.status >= 200 && request.status < 300) {
                    resolve(request);
                }
                else {
                    var error = new Error(request.status + ' ' + (request.responseText || request.statusText));

                    error.isFinal = request.status >= 400 && request.status < 500 && request.status !== 409 && request.status !== 423;

                    reject(error);
                }
            };

            request.onerror = function () {
                reject(new Error('The server is not available'));
            };

            request.send(body);
        });
    }

    async function retry(action) {
        for (var i = 0; ; i++) {
            try {
                return await action(i);
            }
            catch (error) {
                if (error.isFinal || i === RETRY_DELAYS_IN_MS.length) {
                    throw error;
                }

                await new Promise(function (resolve) { setTimeout(resolve, RETRY_DELAYS_IN_MS[i]); });
            }
        }
    }

    async function upload(file, endpoint, metadata, onProgress) {
        var response = await retry(function () {
            return send('POST', endpoint, {
                'Upload-Length': file.size,
                'Upload-Metadata': encodeMetadata(metadata)
            });
        });

        var url = new URL(response.getResponseHeader('Location'), new URL(endpoint, location.href)).href;

        var offset = 0;

        while (offset < file.size) {
            offset = await retry(async function (attempt) {
                if (attempt > 0) { //the part could be saved before the error
                    var state = await send('HEAD', url);

                    offset = Number(state.getResponseHeader('Upload-Offset'));

                    if (offset >= file.size) {
                        return offset;
                    }
                }

                var headers = { 'Upload-Offset': offset, 'Content-Type': 'application/offset+octet-stream' };

                var part = await send('PATCH', url, headers, file.slice(offset, offset + PART_SIZE), function (loaded) {
                    onProgress(offset + loaded);
                });

                return Number(part.getResponseHeader('Upload-Offset'));
            });
        }
    }

    window.uploadBigFile = function (input, name, appName, endpoint) {
        var file = input.files[0];

        if (!file) {
            return;
        }

        var progress = document.getElementById('progress_' + name);

        var status = document.getElementById('status_' + name);

        input.value = '';

        getField(name).value = file.name;

        progress.value = 0;
        progress.hidden = false;

        status.textContent = file.name;

        upload(file, endpoint, {
            fileName: file.name,
            fileType: file.type || 'application/octet-stream',
            appName: appName,
            controlName: name,
            windowId: getField('windowId').value
        }, function (loaded) {
            progress.value = loaded * 100 / file.size;

            status.textContent = file.name + ': ' + Math.floor(progress.value) + '%';
        }).then(function () {
            progress.value = 100;

            status.textContent = file.name + ' is uploaded';
        }).catch(function (error) {
            status.textContent = 'Error: ' + error.message;
        });
    };
})();
