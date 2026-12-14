using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>
    /// Low-level disk I/O for SaveManager's per-category files.
    ///
    /// Each category is one AES-encrypted file under
    /// Application.persistentDataPath/save/&lt;category&gt;.sav containing the JSON-serialized
    /// <see cref="SaveData"/> subclass for that category directly (no intermediate key/value layer).
    ///
    /// This class has no Unity lifecycle and no in-memory cache of its own — SaveManager owns
    /// the cache and dirty-tracking; this is purely "object in, encrypted bytes out" and back.
    /// </summary>
    internal static class SaveStore
    {
        // AES-256 key loaded from AppSecrets (falls back to a public open-source dev key).
        private static byte[] Key => AppSecrets.SaveAesKeyBytes;

        internal static string SaveDirectory => Path.Combine(Application.persistentDataPath, "save");

        /// <summary>Full path for a category's save file, given its file name (e.g. "avatar.sav").</summary>
        public static string PathFor(string fileName) => Path.Combine(SaveDirectory, fileName);

        /// <summary>
        /// Decrypts a save file and returns its raw JSON text, with no type-specific deserialization.
        /// Unlike <see cref="Load{T}"/>, this does NOT swallow errors into a default value — a
        /// missing file or a decrypt/parse failure throws, so a caller inspecting/editing the file
        /// (e.g. an editor tool) finds out immediately rather than silently seeing empty data.
        /// </summary>
        internal static string DecryptFile(string filePath)
        {
            if (!File.Exists(filePath)) throw new FileNotFoundException("Save file not found.", filePath);

            byte[] raw = File.ReadAllBytes(filePath);
            if (raw.Length == 0) return string.Empty;

            return Decrypt(raw);
        }

        /// <summary>Encrypts JSON text and writes it to a save file, overwriting any existing file.</summary>
        internal static void EncryptToFile(string filePath, string json)
        {
            Directory.CreateDirectory(SaveDirectory);
            byte[] raw = Encrypt(json);
            File.WriteAllBytes(filePath, raw);
        }

        /// <summary>
        /// Loads and decrypts a category file, deserializing directly into T. Returns a fresh
        /// <c>new T()</c> (default field values) if the file doesn't exist yet, or if it fails to
        /// decrypt/parse (corrupt or tampered file) — a missing/bad file is treated the same as
        /// "no data saved yet" rather than a fatal error.
        /// </summary>
        public static T Load<T>(string filePath) where T : new()
        {
            try
            {
                if (!File.Exists(filePath)) return new T();

                byte[] raw = File.ReadAllBytes(filePath);
                if (raw.Length == 0) return new T();

                string json = Decrypt(raw);
                return JsonConvert.DeserializeObject<T>(json) ?? new T();
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[SaveStore] Failed to load '{filePath}', starting with defaults. {ex}");
                return new T();
            }
        }

        /// <summary>
        /// Serializes (by the object's runtime type) and encrypts a category's data to disk,
        /// overwriting any existing file.
        /// </summary>
        public static void Save(string filePath, SaveData data)
        {
            try
            {
                Directory.CreateDirectory(SaveDirectory);
                string json = JsonConvert.SerializeObject(data);
                byte[] raw = Encrypt(json);
                LogManager.Log($"[SaveStore] Saving to path {filePath}");
                File.WriteAllBytes(filePath, raw);
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[SaveStore] Failed to save '{filePath}'. {ex}");
            }
        }

        /// <summary>Deletes a category file if it exists.</summary>
        public static void Delete(string filePath)
        {
            try
            {
                if (File.Exists(filePath)) File.Delete(filePath);
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[SaveStore] Failed to delete '{filePath}'. {ex}");
            }
        }

        private static byte[] Encrypt(string plainText)
        {
            using Aes aes = Aes.Create();
            aes.Key = Key;
            aes.GenerateIV();

            using ICryptoTransform encryptor = aes.CreateEncryptor();
            byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
            byte[] cipherBytes = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);

            // Prepend the IV so decryption is self-contained — no separate IV storage needed.
            byte[] result = new byte[aes.IV.Length + cipherBytes.Length];
            Buffer.BlockCopy(aes.IV, 0, result, 0, aes.IV.Length);
            Buffer.BlockCopy(cipherBytes, 0, result, aes.IV.Length, cipherBytes.Length);
            return result;
        }

        private static string Decrypt(byte[] data)
        {
            using Aes aes = Aes.Create();
            aes.Key = Key;

            int ivLength = aes.BlockSize / 8; // 16 bytes for AES
            byte[] iv = new byte[ivLength];
            Buffer.BlockCopy(data, 0, iv, 0, ivLength);
            aes.IV = iv;

            using ICryptoTransform decryptor = aes.CreateDecryptor();
            byte[] cipherBytes = new byte[data.Length - ivLength];
            Buffer.BlockCopy(data, ivLength, cipherBytes, 0, cipherBytes.Length);
            byte[] plainBytes = decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);
            return Encoding.UTF8.GetString(plainBytes);
        }
    }
}
