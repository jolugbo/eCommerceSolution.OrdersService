using BusinessLogicLayer.DTO;
using BusinessLogicLayer.OrdersService.BusinessLogicLayer.DTO;
using eCommerce.OrdersService.BusinessLogicLayer.Policies;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Polly.Bulkhead;
using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json;

namespace BusinessLogicLayer.OrdersService.BusinessLogicLayer.HTTPClients;

public  class ProductsMicroserviceClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<ProductsMicroservicePolicies> _logger;
    private readonly IDistributedCache _distributedCache;
    public ProductsMicroserviceClient(HttpClient httpClient, ILogger<ProductsMicroservicePolicies> logger, IDistributedCache distributedCache)
    {
        _logger = logger;
        _distributedCache = distributedCache;
        _httpClient = httpClient;
    }
    public async Task<ProductDTO?> GetProductById(Guid productID)
    {
        if(productID == Guid.Empty)
        {
            throw new ArgumentException("Product ID cannot be empty.", nameof(productID));
        }


        try
        {
            string cacheKey = $"product:{productID}";
            string? cachedProduct = await _distributedCache.GetStringAsync(cacheKey);
            if (cachedProduct != null)
            {
                return JsonSerializer.Deserialize<ProductDTO>(cachedProduct, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }

            using HttpResponseMessage response = await _httpClient.GetAsync($"api/product/search/product-id/{productID}");
        string responseBody = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
                if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                {
                    ProductDTO? productFromFallBack = JsonSerializer.Deserialize<ProductDTO>(
               responseBody,new JsonSerializerOptions(JsonSerializerDefaults.Web));
                    if (productFromFallBack == null)
                    {
                        throw new NotImplementedException($"Fallback policy was not implemented");
                    }
                    return productFromFallBack;
                }
                else if (response.StatusCode == HttpStatusCode.NotFound) { return null; };
        }
            ProductDTO? product = JsonSerializer.Deserialize<ProductDTO>(
                responseBody,
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (product == null)
            {
                throw new ArgumentException(
           $"Products service returned JSON null for product {productID}", nameof(productID));

            }
            var productJson = JsonSerializer.Serialize(product);
            DistributedCacheEntryOptions options =  new DistributedCacheEntryOptions()
                .SetAbsoluteExpiration(TimeSpan.FromSeconds(300))
                .SetSlidingExpiration(TimeSpan.FromSeconds(100));
            await _distributedCache.SetStringAsync(cacheKey, productJson, options);
            return product;        }
        catch (BulkheadRejectedException exception)
        {
            _logger.LogError(exception, $"Bulkhead rejected the request for product {productID} because the request queue is full");
            ProductDTO product = new ProductDTO(
            ProductID: Guid.Empty,
            ProductName: "Temporarily Unavailable(Bulkhead)",
            Category: "Temporarily Unavailable(Bulkhead)",
            UnitPrice: 0,
            QuantityInStock: 0
            );
            return product;
        }
    }
}
