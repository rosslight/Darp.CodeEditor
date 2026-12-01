// The editor does not format documents, so the YAML server's formatter, prettier, stays out of the bundle: it would be
// a third of it. A request to format fails with this.
export function format() {
    return Promise.reject(new Error("This YAML server does not format documents."));
}
