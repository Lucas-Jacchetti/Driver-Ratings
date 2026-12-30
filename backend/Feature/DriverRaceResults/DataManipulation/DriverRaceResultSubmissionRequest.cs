using System.ComponentModel.DataAnnotations;

namespace backend.Feature.DriverRaceResults.DataManipulation;

public record DriverRaceResultSubmissionRequest(
    [MaxLength(DriverRaceResultSubmissionRequest.MaxResults)] ICollection<DriverRaceResultUpdateDTO> Results
)
{
    // Um grid tem uns 20 pilotos; 50 deixa folga sem aceitar listas gigantes.
    public const int MaxResults = 50;
}
