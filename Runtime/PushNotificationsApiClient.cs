using System;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Unity.Services.Core.Configuration.Internal;
using UnityEngine.Networking;

namespace Unity.Services.PushNotifications
{
    /// <summary>
    /// Client for communicating with the Push Notifications (Cloud Sender) backend API.
    /// </summary>
    internal class PushNotificationsApiClient : IPushNotificationsApiClient
    {
        const string k_CloudEnvironmentKey = "com.unity.services.core.cloud-environment";
        const string k_StagingEnvironment = "staging";

        const string k_ProductionHost = "https://services.api.unity.com";
        const string k_StagingHost = "https://staging.services.api.unity.com";
        const string k_ApiVersionPath = "/cloud-sender/v1";

        const string k_ContentType = "application/json";

        const int k_RequestTimeoutSeconds = 30;

        const int k_PlayerIdLength = 28;
        const int k_MaxDeviceIdBytes = 64;
        const int k_MaxTokenBytes = 512;

        internal const string k_PlatformIos = "ios";
        internal const string k_PlatformAndroid = "android";

        readonly string m_Host;

        string BaseUrl => m_Host + k_ApiVersionPath;

        readonly Func<string> m_GetProjectId;
        readonly Func<string> m_GetEnvironmentId;
        readonly Func<string> m_GetPlayerId;
        readonly Func<string> m_GetAccessToken;
        readonly Func<string> m_GetDeviceId;

        internal PushNotificationsApiClient(
            Func<string> getProjectId,
            Func<string> getEnvironmentId,
            Func<string> getPlayerId,
            Func<string> getAccessToken,
            Func<string> getDeviceId,
            IProjectConfiguration projectConfiguration)
        {
            m_GetProjectId = getProjectId;
            m_GetEnvironmentId = getEnvironmentId;
            m_GetPlayerId = getPlayerId;
            m_GetAccessToken = getAccessToken;
            m_GetDeviceId = getDeviceId;
            m_Host = GetHost(projectConfiguration);
        }

        static string GetHost(IProjectConfiguration projectConfiguration)
        {
            var cloudEnvironment = projectConfiguration?.GetString(k_CloudEnvironmentKey);

            switch (cloudEnvironment)
            {
                case k_StagingEnvironment:
                    return k_StagingHost;
                default:
                    return k_ProductionHost;
            }
        }

        public string SignedInPlayerId
        {
            get
            {
                var playerId = m_GetPlayerId();
                return String.IsNullOrEmpty(playerId) || String.IsNullOrEmpty(m_GetAccessToken()) ? null : playerId;
            }
        }

        /// <summary>
        /// Creates or updates the device token for the current player.
        /// </summary>
        public async Task RegisterDeviceTokenAsync(string deviceToken, DeviceRegistration registration)
        {
            var url = BuildDeviceUrl(out var accessToken);

            ValidateToken(deviceToken);
            ValidatePlatform(registration.Platform);

            var requestBody = new DeviceTokenRequest
            {
                Platform = registration.Platform,
                Token = deviceToken,
                ApnsEnvironment = registration.ApnsEnvironment
            };

            await SendAsync(UnityWebRequest.kHttpVerbPUT, url, requestBody, accessToken);
        }

        /// <summary>
        /// Deletes the device token for the current player, disabling push notifications for this device.
        /// </summary>
        public async Task DeleteDeviceTokenAsync()
        {
            var url = BuildDeviceUrl(out var accessToken);

            // A 404 means the backend already has no device token for this player, which is the
            // state this call is trying to reach, so it is treated as success rather than failure.
            await SendAsync(UnityWebRequest.kHttpVerbDELETE, url, (object)null, accessToken, ignoreNotFound: true);
        }

        string BuildProjectUrl(out string accessToken)
        {
            var projectId = m_GetProjectId();
            var environmentId = m_GetEnvironmentId();
            accessToken = m_GetAccessToken();

            if (String.IsNullOrEmpty(projectId))
                throw new InvalidOperationException("Project ID is not available. Ensure Unity Services are initialized.");
            if (String.IsNullOrEmpty(environmentId))
                throw new InvalidOperationException("Environment ID is not available. Ensure Unity Services are initialized.");

            // A player ID cached from an earlier session is available before sign-in, but the request would only
            // be rejected without a token.
            if (String.IsNullOrEmpty(accessToken))
                throw new InvalidOperationException("Access token is not available. Ensure the player is signed in.");

            return $"{BaseUrl}/projects/{projectId}/environments/{environmentId}";
        }

        string BuildDeviceUrl(out string accessToken)
        {
            var playerId = m_GetPlayerId();
            var deviceId = m_GetDeviceId();

            ValidatePlayerId(playerId);
            ValidateDeviceId(deviceId);

            return $"{BuildProjectUrl(out accessToken)}/players/{playerId}/devices/{deviceId}";
        }

        static void ValidatePlayerId(string playerId)
        {
            if (String.IsNullOrEmpty(playerId))
                throw new InvalidOperationException("Player ID is not available. Ensure the player is authenticated.");

            if (playerId.Length != k_PlayerIdLength || !IsAsciiAlphanumeric(playerId))
            {
                throw new ArgumentException(
                    $"Player ID must be exactly {k_PlayerIdLength} ASCII alphanumeric characters.", nameof(playerId));
            }
        }

        static void ValidateDeviceId(string deviceId)
        {
            if (String.IsNullOrEmpty(deviceId))
                throw new ArgumentException("Device ID must not be empty.", nameof(deviceId));

            if (Encoding.UTF8.GetByteCount(deviceId) > k_MaxDeviceIdBytes)
                throw new ArgumentException($"Device ID must be at most {k_MaxDeviceIdBytes} bytes.", nameof(deviceId));
        }

        static void ValidateToken(string deviceToken)
        {
            if (String.IsNullOrEmpty(deviceToken))
                throw new ArgumentException("Device token must not be empty.", nameof(deviceToken));

            if (Encoding.UTF8.GetByteCount(deviceToken) > k_MaxTokenBytes)
                throw new ArgumentException($"Device token must be at most {k_MaxTokenBytes} bytes.", nameof(deviceToken));
        }

        static void ValidatePlatform(string platform)
        {
            if (platform != k_PlatformIos && platform != k_PlatformAndroid)
            {
                throw new ArgumentException(
                    $"Platform must be \"{k_PlatformIos}\" or \"{k_PlatformAndroid}\", but was \"{platform}\".", nameof(platform));
            }
        }

        static bool IsAsciiAlphanumeric(string value)
        {
            foreach (var c in value)
            {
                bool isAlphanumeric = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
                if (!isAlphanumeric)
                {
                    return false;
                }
            }

            return true;
        }

        async Task SendAsync<T>(string verb, string url, T body, string accessToken, bool ignoreNotFound = false)
        {
            using (var request = new UnityWebRequest(url, verb))
            {
                if (body != null)
                {
                    var json = JsonConvert.SerializeObject(body);
                    request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                    request.SetRequestHeader("Content-Type", k_ContentType);
                }

                request.downloadHandler = new DownloadHandlerBuffer();
                request.timeout = k_RequestTimeoutSeconds;

                if (!String.IsNullOrEmpty(accessToken))
                {
                    request.SetRequestHeader("Authorization", $"Bearer {accessToken}");
                }

                var operation = request.SendWebRequest();

                while (!operation.isDone)
                {
                    await Task.Yield();
                }

                if (ignoreNotFound && request.responseCode == 404)
                {
                    return;
                }

                if (request.result != UnityWebRequest.Result.Success)
                {
                    var errorMessage = $"Push Notifications API request failed: {request.error}";
                    if (!String.IsNullOrEmpty(request.downloadHandler?.text))
                    {
                        errorMessage += $" - {request.downloadHandler.text}";
                    }
                    throw new Exception(errorMessage);
                }
            }
        }

        [Serializable]
        class DeviceTokenRequest
        {
            [JsonProperty("platform")]
            public string Platform { get; set; }

            [JsonProperty("token")]
            public string Token { get; set; }

            [JsonProperty("apnsEnvironment", NullValueHandling = NullValueHandling.Ignore)]
            public string ApnsEnvironment { get; set; }
        }
    }
}
