using backend.Domain.Common;

namespace backend.Feature.Groups.Communities.DataManipulation;

public record CommunityCreationDTO(
    string Name,
    string Description,
    bool IsPublic,
    [HttpsUrl] string? ImgUrl
);
