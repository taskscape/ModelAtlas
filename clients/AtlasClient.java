import java.net.URI;
import java.net.URLEncoder;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.io.IOException;
import java.nio.charset.StandardCharsets;

/** Java 17+ client. JSON responses and command payloads are passed through as strings. */
public final class AtlasClient {
    private final HttpClient http = HttpClient.newHttpClient();
    private final URI root;
    private final String key;
    public AtlasClient(URI server, String landscape, String version, String key) {
        this.root = server.resolve("/v1/landscapes/" + segment(landscape) + "/versions/" + segment(version) + "/");
        this.key = key;
    }
    private static String segment(String value) {return URLEncoder.encode(value, StandardCharsets.UTF_8);}
    public String list(String resource) throws IOException, InterruptedException {
        return request(HttpRequest.newBuilder(root.resolve(segment(resource))).GET());
    }
    public String execute(String commandJson) throws IOException, InterruptedException {
        return request(HttpRequest.newBuilder(root.resolve("commands")).header("Content-Type","application/json")
            .POST(HttpRequest.BodyPublishers.ofString(commandJson)));
    }
    private String request(HttpRequest.Builder builder) throws IOException, InterruptedException {
        var result = http.send(builder.header("Authorization","Bearer " + key).build(),HttpResponse.BodyHandlers.ofString());
        if (result.statusCode()/100 != 2) throw new IOException("HTTP " + result.statusCode() + ": " + result.body());
        return result.body();
    }
}

