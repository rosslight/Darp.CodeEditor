// Connects a server of vscode-languageserver to its client through the host interface of darp-quickjs, from the package
// Darp.QuickJs.Native: host.onmessage, host.send, host.log, host.exit, setTimeout and clearTimeout. Any engine that
// provides them runs the same bundle. A server of an app's own can take this file as it is.
import {
    AbstractMessageReader,
    AbstractMessageWriter,
    createConnection,
    createProtocolConnection,
    Disposable,
    RAL,
} from "vscode-languageserver";

export function log(...values) {
    host.log(values.map(String).join(" "));
}

// The runtime that vscode-jsonrpc needs. Its reader and writer below take whole messages, so it needs no message
// buffers or encodings.
RAL.install({
    console: { error: log, warn: log, info: log, log },
    timer: {
        setTimeout(callback, ms, ...args) {
            const id = setTimeout(callback, ms, ...args);
            return Disposable.create(() => clearTimeout(id));
        },
        // A timer, as Node.js's setImmediate, so that a message that arrived meanwhile, such as a cancellation, is
        // read before the next queued one runs.
        setImmediate(callback, ...args) {
            const id = setTimeout(callback, 0, ...args);
            return Disposable.create(() => clearTimeout(id));
        },
        setInterval(callback, ms, ...args) {
            let id;
            const repeat = () => {
                id = setTimeout(repeat, ms);
                callback(...args);
            };
            id = setTimeout(repeat, ms);
            return Disposable.create(() => clearTimeout(id));
        },
    },
    // Identifiers of progress and registrations, which need to be unique only: a version 4 UUID.
    crypto: {
        randomUUID() {
            const digits = Array.from({ length: 32 }, () => Math.floor(Math.random() * 16).toString(16));
            digits[12] = "4";
            digits[16] = (8 + Math.floor(Math.random() * 4)).toString(16);
            const hex = digits.join("");
            return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
        },
    },
});

class HostMessageReader extends AbstractMessageReader {
    listen(callback) {
        host.onmessage = text => {
            let message;
            try {
                message = JSON.parse(text);
            } catch (error) {
                this.fireError(error);
                return;
            }
            callback(message);
        };
        return Disposable.create(() => {
            host.onmessage = undefined;
        });
    }
}

class HostMessageWriter extends AbstractMessageWriter {
    write(message) {
        try {
            host.send(JSON.stringify(message));
            return Promise.resolve();
        } catch (error) {
            this.fireError(error, message);
            return Promise.reject(error);
        }
    }

    end() {}
}

/** The server's connection to its client. Its exit notification ends the process. */
export function createHostConnection() {
    return createConnection(
        logger => createProtocolConnection(new HostMessageReader(), new HostMessageWriter(), logger),
        { initialize() {}, shutdownReceived: false, exit: code => host.exit(code) }
    );
}
