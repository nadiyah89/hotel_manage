using System;
using System.Threading.Tasks;
using Dotnetdashboard.Domain.Audit;

namespace Dotnetdashboard.Application.Audit
{
    /// <summary>
    /// Central authoritative provider for the Hotel Operational Business Date.
    /// Distinguishes operational accounting date from real-time system timestamps (UTC).
    /// </summary>
    public interface IBusinessDateService
    {
        /// <summary>
        /// Returns the current active Hotel Business Date (Date component only).
        /// </summary>
        Task<DateTime> GetBusinessDateAsync();

        /// <summary>
        /// Returns the persistent HotelBusinessDate entity.
        /// </summary>
        Task<HotelBusinessDate> GetCurrentBusinessDateAsync();
    }
}
