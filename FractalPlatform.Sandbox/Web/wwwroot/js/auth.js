//Sign in by OAuth providers. The page loads this file only if it has the Auth component.
//The thick client writes many pages in one window, so global names should allow to declare them again.

function encodeBase64Url(bytes) {
    return btoa(String.fromCharCode.apply(null, bytes))
        .replace(/\+/g, '-')
        .replace(/\//g, '_')
        .replace(/=+$/, '');
}

function generateCryptoRandomState() {
    return encodeBase64Url(crypto.getRandomValues(new Uint8Array(32)));
}

async function oauthRedirect(endpoint, params) {
    params.state = generateCryptoRandomState();

    localStorage.setItem('state', params.state);

    if (params.code_challenge_method === 'S256') {
        var verifier = generateCryptoRandomState();

        localStorage.setItem('code_verifier', verifier);

        var hash = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(verifier));

        params.code_challenge = encodeBase64Url(new Uint8Array(hash));
    }

    location.href = endpoint + '?' + new URLSearchParams(params);
}

//The provider returns the token in the hash of the url
document.addEventListener('DOMContentLoaded', function () {
    var params = Object.fromEntries(new URLSearchParams(location.hash.substring(1)));

    if (!params.state) {
        return;
    }

    if (params.state !== localStorage.getItem('state')) {
        console.log('State mismatch. Possible CSRF attack');

        return;
    }

    localStorage.setItem('oauth2-test-params', JSON.stringify(params));

    if (window.trySampleRequest) { //the function of the application
        window.trySampleRequest();
    }
});
