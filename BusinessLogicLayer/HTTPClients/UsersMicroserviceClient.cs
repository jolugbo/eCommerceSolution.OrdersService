using BusinessLogicLayer.DTO;
using BusinessLogicLayer.OrdersService.BusinessLogicLayer.DTO;
using DnsClient.Internal;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Polly.CircuitBreaker;
using Polly.Timeout;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace BusinessLogicLayer.OrdersService.BusinessLogicLayer.HTTPClients;

public  class UsersMicroserviceClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<UsersMicroserviceClient> _logger;
    private readonly IDistributedCache _distributedCache;
    public UsersMicroserviceClient(HttpClient httpClient, ILogger<UsersMicroserviceClient> logger, IDistributedCache distributedCache)
    {
        _httpClient = httpClient;
        _logger = logger;
        _distributedCache = distributedCache;
    }
    public async Task<UserDTO?> GetUserById(Guid userId)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("User ID cannot be empty.", nameof(userId));
        }

        try
        {
            string cacheKey = $"user:{userId}";
            string? cachedUser = await _distributedCache.GetStringAsync(cacheKey);
            if (cachedUser != null)
            {
                return JsonSerializer.Deserialize<UserDTO>(cachedUser, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }
            HttpResponseMessage response = await _httpClient.GetAsync($"/api/users/{userId}");

            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.BadRequest)
                {
                    throw new HttpRequestException("Bad request", null, HttpStatusCode.BadRequest);
                }
                else if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                {
                    UserDTO? userFromFallBack = JsonSerializer.Deserialize<UserDTO>(
               await response.Content.ReadAsStringAsync(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
                    if (userFromFallBack == null)
                    {
                        throw new NotImplementedException($"Fallback policy was not implemented");
                    }
                    return userFromFallBack;
                }
                else
                {
                    return null;
                }
            }


            UserDTO? user = await response.Content.ReadFromJsonAsync<UserDTO>();

            if (user == null)
            {
                throw new ArgumentException("Invalid User ID");
            }
            var userJson = JsonSerializer.Serialize(user);
            DistributedCacheEntryOptions options = new DistributedCacheEntryOptions()
                .SetAbsoluteExpiration(TimeSpan.FromMinutes(5))
                .SetSlidingExpiration(TimeSpan.FromMinutes(3));
            await _distributedCache.SetStringAsync(cacheKey, userJson, options);
            return user;

        }
        catch (BrokenCircuitException exception)
        {
            _logger.LogError($"{exception}, Request Failed because Circuit breaker is in open state, returning dummy data.");
            return new UserDTO(
                      PersonName: "Temporarily Unavailable (circuit breaker)",
                      Email: "Temporarily Unavailable (circuit breaker)",
                      Gender: "Temporarily Unavailable (circuit breaker)",
                      UserId: Guid.Empty
                      );
        }
        catch (TimeoutRejectedException exception)
        {
            _logger.LogError($"{exception}, Request Failed because Timeout has occured, returning dummy data.");
            return new UserDTO(
                      PersonName: "Temporarily Unavailable (timeout)",
                      Email: "Temporarily Unavailable (timeout)",
                      Gender: "Temporarily Unavailable (timeout)",
                      UserId: Guid.Empty
                      );
        }
    }
}
