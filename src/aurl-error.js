export class AurlError extends Error {
  constructor(code, message) {
    super(message);
    this.name = "AurlError";
    this.code = code;
  }
}
