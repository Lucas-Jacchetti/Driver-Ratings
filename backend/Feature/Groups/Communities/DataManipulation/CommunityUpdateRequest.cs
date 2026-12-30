using backend.Domain.Common;

namespace backend.Feature.Groups.Communities.DataManipulation;

public record CommunityUpdateRequest(
    string? Name,
    string? Description,
    bool? IsPublic,
    [HttpsUrl] string? ImgUrl
);
