using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Presentation;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.CloudSync;

internal sealed partial class CloudSyncService
{
    private CancellationTokenSource _presentationAccount = new();
    private bool _changingPresentationAccount;
    private readonly Dictionary<string, HostedPublication> _publications = new(StringComparer.Ordinal);
    private Task _retiringPublications = Task.CompletedTask;

    private sealed record HostedPublication(PresentationConnection Connection, CloudPresentation Session);

    public ICloudPresentationConnection OpenPresentationConnection() => _disposed || _changingPresentationAccount
        || string.IsNullOrWhiteSpace(_state.ServiceUrl) || string.IsNullOrWhiteSpace(_state.UserId)
        ? null
        : new PresentationConnection(this, new Uri(ValidateServiceUrl(_state.ServiceUrl)), _state.UserId, _presentationAccount.Token);

    private Task InvalidatePresentationAccount()
    {
        var old = _presentationAccount;
        var scope = old.Token;
        _presentationAccount = new();
        Task retirement;
        try { old.Cancel(); }
        finally
        {
            old.Dispose();
            retirement = RetirePublications(scope);
        }
        return retirement;
    }

    private bool RememberPublication(PresentationConnection connection, CloudPresentation session)
    {
        lock (_publications)
        {
            if (_disposed || connection.AccountLifetime.IsCancellationRequested) return false;
            _publications.Add(session.Id, new(connection, session));
            return true;
        }
    }

    private bool OwnsPublication(PresentationConnection connection, string id)
    {
        lock (_publications) return _publications.TryGetValue(id, out var entry) && ReferenceEquals(entry.Connection, connection);
    }

    private void ForgetPublication(PresentationConnection connection, string id)
    {
        lock (_publications)
            if (_publications.TryGetValue(id, out var entry) && ReferenceEquals(entry.Connection, connection)) _publications.Remove(id);
    }

    private Task RetirePublications(CancellationToken? scope = null)
    {
        lock (_publications)
        {
            var ended = _publications.Values.Where(entry => scope is null || entry.Connection.AccountLifetime == scope).ToArray();
            foreach (var publication in ended) _publications.Remove(publication.Session.Id);
            if (ended.Length != 0)
            {
                var stopping = StopPublicationsAsync(ended);
                _retiringPublications = _retiringPublications.IsCompletedSuccessfully
                    ? stopping : Task.WhenAll(_retiringPublications, stopping);
            }
            return _retiringPublications;
        }
    }

    private static async Task StopPublicationsAsync(HostedPublication[] publications)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await Task.WhenAll(publications.Select(item => StopQuietlyAsync(item.Connection, item.Session, limit.Token))).ConfigureAwait(false);
    }

    private static async Task StopQuietlyAsync(PresentationConnection connection, CloudPresentation session, CancellationToken token)
    {
        try { await connection.StopRemoteAsync(session, token).ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or HttpRequestException or OperationCanceledException
            or InvalidOperationException or InvalidDataException or UnauthorizedAccessException) { }
    }

    private sealed class PresentationConnection(CloudSyncService owner, Uri endpoint, string account, CancellationToken scope)
        : ICloudPresentationConnection
    {
        private const string Presentations = "v1/presentations";
        private const int MaxResponse = 720 * 1024;
        private static readonly JsonSerializerOptions ProtocolJson = new(JsonSerializerDefaults.Web)
        { MaxDepth = 10, AllowDuplicateProperties = false };
        private string _bearer;
        public CancellationToken AccountLifetime => scope;

        public async Task<CloudPresentation[]> ListAsync(CancellationToken token)
        {
            var response = await SendAsync<PresentationList>(HttpMethod.Get, Presentations, token);
            if (response?.Items is not { Length: <= 4 }) throw new InvalidDataException();
            foreach (var item in response.Items) ValidateSession(item);
            return response.Items;
        }

        public async Task<CloudPresentation> StartAsync(string kind, string title, CancellationToken token)
        {
            if (kind is not ("screen" or "lab") || !ExperimentFrame.ValidText(title, ExperimentFrame.MaxTitle))
                throw new InvalidDataException();
            // Learn the ID even if the user presses Stop while the create request is in flight.
            // The caller observes its own cancellation after this and can then stop the new session.
            token.ThrowIfCancellationRequested();
            var session = await SendAsync<CloudPresentation>(HttpMethod.Post, Presentations, CancellationToken.None, new { kind, title });
            ValidateSession(session);
            if (session.Kind != kind || session.Revision != 0) throw new InvalidDataException();
            if (!owner.RememberPublication(this, session))
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await StopQuietlyAsync(this, session, cleanup.Token);
                throw new OperationCanceledException(scope);
            }
            return session;
        }

        public async Task PublishAsync(CloudPresentation session, CloudPresentationFrame frame, CancellationToken token)
        {
            ValidateSession(session);
            if (!owner.OwnsPublication(this, session.Id)) throw new OperationCanceledException(scope);
            int seq = frame.Revision;
            if (seq <= 0) throw new InvalidDataException();
            object data;
            if (session.Kind == "lab")
            {
                if (frame.Experiment?.Seq != seq || frame.Jpeg is not null) throw new InvalidDataException();
                using var json = JsonDocument.Parse(frame.Experiment.Encode());
                data = json.RootElement.Clone();
            }
            else
            {
                if (frame.Experiment is not null) throw new InvalidDataException();
                PresentationScreen.ValidateJpeg(frame.Jpeg);
                data = Convert.ToBase64String(frame.Jpeg);
            }
            var reply = await SendAsync<PresentationRevision>(HttpMethod.Post, PathFor(session, "frame"), token, new { seq, data });
            if (reply?.Revision != seq) throw new InvalidDataException();
        }

        public async Task<CloudPresentationFrame> ReceiveAsync(CloudPresentation session, int after, CancellationToken token)
        {
            if (after < 0) throw new ArgumentOutOfRangeException(nameof(after));
            var reply = await SendAsync<PresentationData>(HttpMethod.Get, PathFor(session, "frame?after=" + after.ToString(System.Globalization.CultureInfo.InvariantCulture)), token);
            if (reply is null) return null; // The publisher ended or the session timed out.
            if (reply.Revision < after) throw new InvalidDataException();
            if (reply.Data.ValueKind == JsonValueKind.Null)
                return reply.Revision == after ? new(reply.Revision) : throw new InvalidDataException();
            if (reply.Revision <= after) throw new InvalidDataException();
            if (session.Kind == "lab")
            {
                if (reply.Data.ValueKind != JsonValueKind.Object) throw new InvalidDataException();
                var experiment = ExperimentFrame.Parse(Encoding.UTF8.GetBytes(reply.Data.GetRawText()));
                if (experiment.Seq != reply.Revision) throw new InvalidDataException();
                return new(reply.Revision, Experiment: experiment);
            }
            if (reply.Data.ValueKind != JsonValueKind.String || reply.Data.GetString() is not { Length: <= 699052 } base64)
                throw new InvalidDataException();
            byte[] jpeg;
            try { jpeg = Convert.FromBase64String(base64); }
            catch (FormatException error) { throw new InvalidDataException("Invalid presentation image.", error); }
            PresentationScreen.ValidateJpeg(jpeg);
            return new(reply.Revision, Jpeg: jpeg);
        }

        public async Task StopAsync(CloudPresentation session, CancellationToken token)
        {
            ValidateSession(session);
            if (!owner.OwnsPublication(this, session.Id)) return;
            await StopRemoteAsync(session, token);
            owner.ForgetPublication(this, session.Id);
        }

        internal async Task StopRemoteAsync(CloudPresentation session, CancellationToken token)
        {
            // On logout or disposal, only this publication's original account and endpoint
            // may be used. A refresh for that same account may have rotated its bearer.
            string current = owner._state.UserId == account && owner._state.ServiceUrl == endpoint.AbsoluteUri
                ? owner._accessToken : null;
            if ((current ?? _bearer) is not { } bearer) return;
            var result = await RequestAsync<PresentationStopped>(HttpMethod.Post, PathFor(session, "stop"), bearer, token, new { },
                allowMissing: true).ConfigureAwait(false);
            if (result is { Stopped: false }) throw new InvalidDataException("Cloud presentation did not stop.");
        }

        private async Task<T> SendAsync<T>(HttpMethod method, string path, CancellationToken token, object data = null) where T : class
        {
            using var request = CancellationTokenSource.CreateLinkedTokenSource(scope, token, owner._lifetime.Token);
            request.CancelAfter(TimeSpan.FromSeconds(15));
            CheckAccount();
            string bearer = owner._accessToken;
            if (bearer is null || owner._accessUntil <= DateTimeOffset.UtcNow.AddSeconds(30))
            {
                // Serialize a refresh with sign-in and account changes, while an existing
                // token lets presentation traffic continue during board backup.
                await owner._gate.WaitAsync(request.Token);
                try
                {
                    CheckAccount();
                    await owner.EnsureAccessAsync(request.Token);
                    bearer = owner._accessToken;
                }
                finally { owner._gate.Release(); }
            }
            CheckAccount();
            if (bearer is null) throw new UnauthorizedAccessException(Loc.T("app.presentation.accessLost"));
            _bearer = bearer;
            return await RequestAsync<T>(method, path, bearer, request.Token, data);

            void CheckAccount()
            {
                request.Token.ThrowIfCancellationRequested();
                if (owner._state.UserId != account || owner._changingPresentationAccount)
                    throw new UnauthorizedAccessException(Loc.T("app.presentation.accessLost"));
            }
        }

        private async Task<T> RequestAsync<T>(HttpMethod method, string path, string bearer, CancellationToken token,
            object data, bool allowMissing = false) where T : class
        {
            using var request = new HttpRequestMessage(method, new Uri(endpoint, path));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            if (data is not null) request.Content = JsonContent.Create(data, options: ProtocolJson);
            using var response = await owner._api.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new UnauthorizedAccessException(Loc.T("app.presentation.accessLost"));
            if (response.StatusCode == HttpStatusCode.NotFound &&
                (allowMissing || method == HttpMethod.Get && path != Presentations)) return null;
            if (!response.IsSuccessStatusCode)
                throw new IOException(Loc.T("modules.other.cloudSync.service.requestFailed", (int)response.StatusCode));
            if (response.Content.Headers.ContentLength > MaxResponse) throw new InvalidDataException();

            await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            byte[] chunk = new byte[8192];
            int count;
            while ((count = await source.ReadAsync(chunk, token).ConfigureAwait(false)) != 0)
            {
                if (buffer.Length + count > MaxResponse) throw new InvalidDataException();
                buffer.Write(chunk, 0, count);
            }
            try { return JsonSerializer.Deserialize<T>(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), ProtocolJson) ?? throw new InvalidDataException(); }
            catch (JsonException error) { throw new InvalidDataException("Invalid cloud presentation response.", error); }
        }

        private static string PathFor(CloudPresentation session, string action)
        {
            ValidateSession(session);
            return $"{Presentations}/{session.Id}/{action}";
        }

        private static void ValidateSession(CloudPresentation session)
        {
            if (session is not { Id.Length: 32, Kind: "lab" or "screen", Revision: >= 0 }
                || !session.Id.All(char.IsAsciiHexDigitLower) || !ExperimentFrame.ValidText(session.Title, ExperimentFrame.MaxTitle))
                throw new InvalidDataException();
        }

        private sealed record PresentationList(CloudPresentation[] Items);
        private sealed record PresentationRevision(int Revision);
        private sealed record PresentationData(int Revision, JsonElement Data);
        private sealed record PresentationStopped(bool Stopped);
    }
}
