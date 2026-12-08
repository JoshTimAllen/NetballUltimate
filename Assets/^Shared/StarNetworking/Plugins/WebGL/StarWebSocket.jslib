// StarNetworking WebSocket bridge for WebGL builds.
// Each socket gets a handle (its index in the list). Browser events are queued per socket and C# pulls them each
// frame through StarWS_PeekLength and StarWS_Dequeue. Event types: 0 open, 1 message, 2 closed, 3 error.
// Errors are always followed by a close, so the error type is not reported to C#.
var StarWebSocketLib = {
    $StarWS: {
        sockets: [],
        pushEvent: function (handle, type, payload) {
            StarWS.sockets[handle].events.push({ type: type, payload: payload });
        }
    },

    StarWS_Open: function (urlPtr) {
        var url = UTF8ToString(urlPtr);
        var handle = StarWS.sockets.length;
        var socket = { ws: null, events: [] };
        StarWS.sockets.push(socket);

        var ws = new WebSocket(url);
        ws.binaryType = "arraybuffer";
        ws.onopen = function () {
            StarWS.pushEvent(handle, 0, null);
        };
        ws.onmessage = function (e) {
            var bytes = (typeof e.data === "string") ? new TextEncoder().encode(e.data) : new Uint8Array(e.data);
            StarWS.pushEvent(handle, 1, bytes);
        };
        ws.onerror = function () {
            StarWS.pushEvent(handle, 3, null);
        };
        ws.onclose = function () {
            StarWS.pushEvent(handle, 2, null);
        };
        socket.ws = ws;
        return handle;
    },

    StarWS_Send: function (handle, dataPtr, length) {
        var socket = StarWS.sockets[handle];
        if (!socket || socket.ws.readyState !== 1) {
            return;
        }
        // Copy out of the Emscripten heap, because the browser sends asynchronously.
        socket.ws.send(HEAPU8.slice(dataPtr, dataPtr + length));
    },

    StarWS_Close: function (handle) {
        var socket = StarWS.sockets[handle];
        if (socket && socket.ws.readyState < 2) {
            socket.ws.close(1000);
        }
    },

    StarWS_State: function (handle) {
        var socket = StarWS.sockets[handle];
        return socket ? socket.ws.readyState : 3;
    },

    // Length of the next queued event, or -1 when the queue is empty.
    StarWS_PeekLength: function (handle) {
        var socket = StarWS.sockets[handle];
        if (!socket || socket.events.length === 0) {
            return -1;
        }
        var next = socket.events[0];
        return next.payload ? next.payload.length : 0;
    },

    // Removes the next event, copies its payload into dst, and returns its type.
    StarWS_Dequeue: function (handle, dstPtr, capacity) {
        var next = StarWS.sockets[handle].events.shift();
        if (next.payload) {
            HEAPU8.set(next.payload.subarray(0, capacity), dstPtr);
        }
        return next.type;
    }
};

autoAddDeps(StarWebSocketLib, "$StarWS");
mergeInto(LibraryManager.library, StarWebSocketLib);
