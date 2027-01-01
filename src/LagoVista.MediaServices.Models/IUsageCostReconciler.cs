using LagoVista.Core.Models;
using System;
using System.Threading.Tasks;

namespace LagoVista.MediaServices.Models
{
    public interface IUsageCostReconciler
    {
        // Null means fill a missing calculated cost from the original event's rate.
        // False means the matching original event has not been found; retry reconciliation.
        Task<bool> ReconcileAsync(Guid eventId, string idempotencyKey, string eventType,
            decimal? confirmedCost, EntityHeader org, EntityHeader user);
        // Timestamp hints locate pre-indexed legacy hourly archives; identity still must match.
        Task<bool> ReconcileAsync(Guid eventId, string idempotencyKey, string eventType,
            decimal? confirmedCost, EntityHeader org, EntityHeader user, DateTime? eventTimestampUtc)
            => ReconcileAsync(eventId, idempotencyKey, eventType, confirmedCost, org, user);
    }
}
