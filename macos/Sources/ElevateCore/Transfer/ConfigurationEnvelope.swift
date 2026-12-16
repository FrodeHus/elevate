import Foundation
import CryptoKit
import CommonCrypto

/// The password-protected `.elevate` envelope, v1: PBKDF2-HMAC-SHA256 (600,000 rounds, 32-byte key)
/// over the NFC-normalised UTF-8 password, then AES-256-GCM over the exact plaintext bytes with
/// the AAD `elevate.encrypted/v1`. Fixed parameters: nothing in a file can change the cost.
public enum ConfigurationEnvelope {
    public static let format = "elevate.encrypted"
    static let aad = Data("elevate.encrypted/v1".utf8)
    static let iterations: UInt32 = 600_000
    static let saltLength = 16, nonceLength = 12, tagLength = 16

    /// Encrypts `plaintext` with a fresh random salt and nonce. Slow by design: call off the main thread.
    public static func seal(_ plaintext: Data, password: String) throws -> Data {
        try seal(plaintext, password: password, salt: random(saltLength), nonce: random(nonceLength))
    }

    /// Fixed salt and nonce, for the interoperability vector only.
    static func seal(_ plaintext: Data, password: String, salt: Data, nonce: Data) throws -> Data {
        guard !password.isEmpty else { throw TransferError.cannotUnlock }
        let key = try deriveKey(password, salt: salt)
        let box = try AES.GCM.seal(plaintext, using: key, nonce: AES.GCM.Nonce(data: nonce), authenticating: aad)
        let envelope = JSONValue.object([
            ("format", .string(format)), ("version", .number("1")),
            ("salt", .string(salt.base64EncodedString())), ("nonce", .string(nonce.base64EncodedString())),
            ("ciphertext", .string(box.ciphertext.base64EncodedString())), ("tag", .string(box.tag.base64EncodedString())),
        ])
        return envelope.serialized()
    }

    /// The plaintext, authenticated before anything reads it. A wrong password and a changed byte
    /// fail the same way. Slow by design: call off the main thread.
    public static func open(_ file: Data, password: String) throws -> Data {
        guard file.count <= ConfigurationFile.maxFileBytes else { throw TransferError.tooLarge }
        let root = try JSONValue.parse(file)
        try ConfigurationFile.Header.check(root, format: format)
        guard case .object(let members) = root else { throw TransferError.invalid }
        let allowed: Set = ["format", "version", "salt", "nonce", "ciphertext", "tag"]
        let fields = Dictionary(members, uniquingKeysWith: { a, _ in a })
        guard members.allSatisfy({ allowed.contains($0.0) }), fields.count == allowed.count else { throw TransferError.invalid }
        func bytes(_ name: String, length: Int?) throws -> Data {
            // Canonical Base64 only: decoding and re-encoding must give back the same text.
            guard case .string(let text)? = fields[name], let data = Data(base64Encoded: text),
                  data.base64EncodedString() == text, !data.isEmpty, length.map({ data.count == $0 }) ?? true
            else { throw TransferError.invalid }
            return data
        }
        // Lengths are checked before the expensive derivation.
        let salt = try bytes("salt", length: saltLength), nonce = try bytes("nonce", length: nonceLength)
        let tag = try bytes("tag", length: tagLength), ciphertext = try bytes("ciphertext", length: nil)
        guard ciphertext.count <= ConfigurationFile.maxPlaintextBytes else { throw TransferError.tooLarge }
        guard !password.isEmpty else { throw TransferError.cannotUnlock }
        do {
            let box = try AES.GCM.SealedBox(nonce: AES.GCM.Nonce(data: nonce), ciphertext: ciphertext, tag: tag)
            return try AES.GCM.open(box, using: try deriveKey(password, salt: salt), authenticating: aad)
        } catch {
            throw TransferError.cannotUnlock
        }
    }

    /// NFC, UTF-8, untrimmed: the same password typed with a precomposed or decomposed letter
    /// derives the same key.
    static func deriveKey(_ password: String, salt: Data) throws -> SymmetricKey {
        let secret = Array(password.precomposedStringWithCanonicalMapping.utf8)
        var key = [UInt8](repeating: 0, count: 32)
        let status = secret.withUnsafeBufferPointer { p in
            salt.withUnsafeBytes { s in
                p.withMemoryRebound(to: Int8.self) { chars in
                    CCKeyDerivationPBKDF(CCPBKDFAlgorithm(kCCPBKDF2), chars.baseAddress, chars.count,
                                         s.bindMemory(to: UInt8.self).baseAddress, salt.count,
                                         CCPseudoRandomAlgorithm(kCCPRFHmacAlgSHA256), iterations, &key, key.count)
                }
            }
        }
        guard status == kCCSuccess else { throw TransferError.cannotUnlock }
        defer { key.withUnsafeMutableBytes { $0.initializeMemory(as: UInt8.self, repeating: 0) } }
        return SymmetricKey(data: key)
    }

    private static func random(_ count: Int) throws -> Data {
        var bytes = [UInt8](repeating: 0, count: count)
        guard SecRandomCopyBytes(kSecRandomDefault, count, &bytes) == errSecSuccess else { throw TransferError.cannotUnlock }
        return Data(bytes)
    }
}
