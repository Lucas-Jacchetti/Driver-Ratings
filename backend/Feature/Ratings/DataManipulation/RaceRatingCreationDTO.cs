using System.ComponentModel.DataAnnotations;

namespace backend.Feature.Ratings.DataManipulation;

public record RaceRatingCreationDTO(
    Guid RaceId,
    [MaxLength(RaceRatingCreationDTO.MaxRatings)] ICollection<RatingCreationDTO> Ratings
)
{
    // Um grid tem uns 20 pilotos; 50 deixa folga sem aceitar listas gigantes.
    public const int MaxRatings = 50;
}
